using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace SmallGames
{
    /// <summary>
    /// 揭棋 / 技能象棋一局的局域网连接。房主监听 TCP 并广播房间，加入方连上后只收发着法。
    /// 揭棋在 Hello 里带发牌种子，保证双方暗子一致。
    /// 加入优先直连房主；连不上时发 UDP 请求，由房主回拨（避开电脑防火墙拦入站）。
    /// 网络线程只入队，走子、和棋和认输必须在主线程 <see cref="TryTake"/>。
    /// </summary>
    public sealed class XiangqiLanLink : IXiangqiPeerLink
    {
        struct Packed
        {
            public byte FromX;
            public byte FromY;
            public byte ToX;
            public byte ToY;
            public ushort Ply;
        }

        struct Inbox
        {
            public byte Kind;
            public Packed Move;
        }

        /// <summary>主线程取出的一条消息。走子另带坐标和步号。</summary>
        public const byte InboxMove = 1;
        public const byte InboxDrawAsk = 2;
        public const byte InboxDrawYes = 3;
        public const byte InboxDrawNo = 4;
        public const byte InboxResign = 5;

        const byte Hello = 1;
        const byte Move = 2;
        const byte Bye = 3;
        const byte DrawAsk = 4;
        const byte DrawAnswer = 5;
        const byte Resign = 6;

        readonly object _gate = new object();
        readonly object _write = new object();
        readonly Queue<Inbox> _inbox = new Queue<Inbox>(32);
        XiangqiLanKind _kind;
        int _dealSeed;
        bool _isHost;
        byte[] _beacon;
        byte[] _helloBody;

        TcpListener _listener;
        TcpClient _tcp;
        Socket _udp;
        Thread _thread;
        bool _run;
        bool _ready;
        bool _failed;
        bool _peerAbandoned;
        string _failMessage;

        public bool Ready
        {
            get
            {
                lock (_gate)
                    return _ready;
            }
        }

        public bool Failed
        {
            get
            {
                lock (_gate)
                    return _failed;
            }
        }

        public string FailMessage
        {
            get
            {
                lock (_gate)
                    return _failMessage;
            }
        }

        public bool PeerAbandoned
        {
            get
            {
                lock (_gate)
                    return _peerAbandoned;
            }
        }

        /// <summary>加入方从房主 Hello 里拿到的发牌种子。揭棋用它对齐暗子。</summary>
        public int DealSeed
        {
            get
            {
                lock (_gate)
                    return _dealSeed;
            }
        }

        public bool IsHost
        {
            get
            {
                lock (_gate)
                    return _isHost;
            }
        }

        /// <param name="dealSeed">揭棋发牌种子；技能象棋可传 1。</param>
        public bool StartHost(XiangqiLanKind kind, int dealSeed)
        {
            if (!CanUseSockets())
                return false;
            _kind = kind;
            _isHost = true;
            _dealSeed = dealSeed < 1 ? 1 : dealSeed;
            _helloBody = PackSeed(_dealSeed);
            XiangqiLanNet.AcquireWifi();
            try
            {
                _beacon = XiangqiLanNet.MakeBeacon(kind);
                _udp = XiangqiLanNet.OpenUdp();
                _listener = new TcpListener(IPAddress.Any, XiangqiLanNet.TcpPort);
                _listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                _listener.Start();
            }
            catch (Exception)
            {
                Fail("房间端口被占用");
                return false;
            }

            _run = true;
            _thread = new Thread(HostLoop);
            _thread.IsBackground = true;
            _thread.Start();
            return true;
        }

        public bool StartGuest(XiangqiLanKind kind, string ip)
        {
            if (!CanUseSockets())
                return false;
            if (string.IsNullOrEmpty(ip))
            {
                Fail("没有可加入的房间");
                return false;
            }

            _kind = kind;
            _isHost = false;
            XiangqiLanNet.AcquireWifi();
            _run = true;
            _thread = new Thread(() => GuestLoop(ip));
            _thread.IsBackground = true;
            _thread.Start();
            return true;
        }

        /// <summary>取出下一条对方消息。没有消息时返回 false。必须在主线程调用。</summary>
        public bool TryTake(out byte kind, out int fromX, out int fromY, out int toX, out int toY, out int ply)
        {
            lock (_gate)
            {
                if (_inbox.Count == 0)
                {
                    kind = 0;
                    fromX = 0;
                    fromY = 0;
                    toX = 0;
                    toY = 0;
                    ply = 0;
                    return false;
                }

                var item = _inbox.Dequeue();
                kind = item.Kind;
                fromX = item.Move.FromX;
                fromY = item.Move.FromY;
                toX = item.Move.ToX;
                toY = item.Move.ToY;
                ply = item.Move.Ply;
                return true;
            }
        }

        public void SendMove(int fromX, int fromY, int toX, int toY, int ply)
        {
            var body = new byte[6];
            body[0] = (byte)fromX;
            body[1] = (byte)fromY;
            body[2] = (byte)toX;
            body[3] = (byte)toY;
            body[4] = (byte)(ply & 255);
            body[5] = (byte)((ply >> 8) & 255);
            Send(Move, body);
        }

        public void SendDrawAsk()
        {
            Send(DrawAsk, null);
        }

        public void SendDrawAnswer(bool agree)
        {
            Send(DrawAnswer, new byte[] { (byte)(agree ? 1 : 0) });
        }

        public void SendResign()
        {
            Send(Resign, null);
        }

        public void Dispose()
        {
            _run = false;
            Send(Bye, null);
            CloseAll();
            if (_thread != null && _thread.IsAlive)
                _thread.Join(200);
            _thread = null;
            XiangqiLanNet.ReleaseWifi();
        }

        bool CanUseSockets()
        {
#if UNITY_WEBGL
            Fail("微信小游戏里还不能局域网对战");
            return false;
#else
            return true;
#endif
        }

        void HostLoop()
        {
            var nextBeacon = 0;
            var buffer = new byte[16];
            var remote = new IPEndPoint(IPAddress.Any, 0);
            var broadcast = new IPEndPoint(IPAddress.Broadcast, XiangqiLanNet.UdpPort);
            while (_run && _listener != null)
            {
                var now = Environment.TickCount;
                if (_udp != null && unchecked(now - nextBeacon) >= 0)
                {
                    nextBeacon = unchecked(now + 500);
                    try
                    {
                        if (_beacon == null)
                            _beacon = XiangqiLanNet.MakeBeacon(_kind);
                        _udp.SendTo(_beacon, broadcast);
                    }
                    catch (Exception)
                    {
                    }
                }

                if (_udp != null)
                {
                    try
                    {
                        while (_udp.Available > 0)
                        {
                            EndPoint from = remote;
                            var size = _udp.ReceiveFrom(buffer, ref from);
                            var point = from as IPEndPoint;
                            if (point == null)
                                continue;
                            if (XiangqiLanNet.MatchTag(_kind, buffer, size, (byte)'?'))
                            {
                                _udp.SendTo(_beacon ?? XiangqiLanNet.MakeBeacon(_kind), point);
                                continue;
                            }

                            // 加入方连不上时发回拨请求，房主主动连过去。
                            if (XiangqiLanNet.TryReadJoinAsk(_kind, buffer, size, out var port) && DialGuest(point.Address, port))
                            {
                                ReadLoop();
                                return;
                            }
                        }
                    }
                    catch (Exception)
                    {
                    }
                }

                if (!_listener.Pending())
                {
                    Thread.Sleep(40);
                    continue;
                }

                try
                {
                    _tcp = _listener.AcceptTcpClient();
                    _tcp.NoDelay = true;
                    Send(Hello, _helloBody);
                    lock (_gate)
                        _ready = true;
                    StopListener();
                    ReadLoop();
                }
                catch (Exception)
                {
                    if (_run)
                        Fail("对手离开了");
                }

                return;
            }
        }

        bool DialGuest(IPAddress address, int port)
        {
            if (address == null || port <= 0)
                return false;
            try
            {
                var client = new TcpClient();
                var wait = client.BeginConnect(address, port, null, null);
                if (!wait.AsyncWaitHandle.WaitOne(4000))
                {
                    try
                    {
                        client.Close();
                    }
                    catch (Exception)
                    {
                    }

                    return false;
                }

                client.EndConnect(wait);
                client.NoDelay = true;
                _tcp = client;
                Send(Hello, _helloBody);
                lock (_gate)
                    _ready = true;
                StopListener();
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        void GuestLoop(string ip)
        {
            if (!XiangqiLanNet.TryParseIp(ip, out var address))
            {
                Fail("房间地址不对");
                return;
            }

            // 先直连房主；Android/电脑上 BeginConnect(字符串) 可能去 DNS，离线就失败。
            for (var attempt = 0; attempt < 3 && _run; attempt++)
            {
                if (TryConnectHost(address))
                {
                    ReadLoop();
                    return;
                }

                Thread.Sleep(300);
            }

            if (!_run)
                return;

            // 直连失败：本机开监听，UDP 请房主回拨（电脑防火墙常拦入站、放行出站）。
            if (WaitForDialBack(address))
            {
                ReadLoop();
                return;
            }

            if (_run)
                Fail("连不上房主");
        }

        bool TryConnectHost(IPAddress address)
        {
            TcpClient client = null;
            try
            {
                client = new TcpClient();
                var wait = client.BeginConnect(address, XiangqiLanNet.TcpPort, null, null);
                if (!wait.AsyncWaitHandle.WaitOne(3500))
                {
                    client.Close();
                    return false;
                }

                client.EndConnect(wait);
                client.NoDelay = true;
                client.ReceiveTimeout = 8000;
                _tcp = client;
                if (!ReadOne(out var type, out var body) || type != Hello || !TryTakeSeed(body))
                {
                    try
                    {
                        client.Close();
                    }
                    catch (Exception)
                    {
                    }

                    _tcp = null;
                    return false;
                }

                client.ReceiveTimeout = 0;
                lock (_gate)
                    _ready = true;
                return true;
            }
            catch (Exception)
            {
                if (client != null)
                {
                    try
                    {
                        client.Close();
                    }
                    catch (Exception)
                    {
                    }
                }

                _tcp = null;
                return false;
            }
        }

        bool WaitForDialBack(IPAddress host)
        {
            TcpListener listen = null;
            Socket udp = null;
            try
            {
                listen = new TcpListener(IPAddress.Any, XiangqiLanNet.GuestListenPort);
                listen.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                listen.Start();
                udp = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                udp.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                udp.Bind(new IPEndPoint(IPAddress.Any, 0));
                var ask = XiangqiLanNet.MakeJoinAsk(_kind, XiangqiLanNet.GuestListenPort);
                var target = new IPEndPoint(host, XiangqiLanNet.UdpPort);
                var deadline = unchecked(Environment.TickCount + 8000);
                var nextAsk = 0;
                while (_run && unchecked(deadline - Environment.TickCount) > 0)
                {
                    var now = Environment.TickCount;
                    if (unchecked(now - nextAsk) >= 0)
                    {
                        nextAsk = unchecked(now + 500);
                        try
                        {
                            udp.SendTo(ask, target);
                        }
                        catch (Exception)
                        {
                        }
                    }

                    if (listen.Pending())
                    {
                        _tcp = listen.AcceptTcpClient();
                        _tcp.NoDelay = true;
                        _tcp.ReceiveTimeout = 8000;
                        if (!ReadOne(out var type, out var body) || type != Hello || !TryTakeSeed(body))
                        {
                            try
                            {
                                _tcp.Close();
                            }
                            catch (Exception)
                            {
                            }

                            _tcp = null;
                            continue;
                        }

                        _tcp.ReceiveTimeout = 0;
                        lock (_gate)
                            _ready = true;
                        return true;
                    }

                    Thread.Sleep(40);
                }
            }
            catch (Exception)
            {
            }
            finally
            {
                if (listen != null)
                {
                    try
                    {
                        listen.Stop();
                    }
                    catch (Exception)
                    {
                    }
                }

                if (udp != null)
                {
                    try
                    {
                        udp.Close();
                    }
                    catch (Exception)
                    {
                    }
                }
            }

            return false;
        }

        void ReadLoop()
        {
            while (_run)
            {
                if (!ReadOne(out var type, out var body))
                {
                    if (_run)
                        Fail("对手离开了");
                    return;
                }

                if (type == Bye)
                {
                    Fail("对手离开了");
                    return;
                }

                if (type == Move && body != null && body.Length >= 6)
                {
                    Enqueue(InboxMove, new Packed
                    {
                        FromX = body[0],
                        FromY = body[1],
                        ToX = body[2],
                        ToY = body[3],
                        Ply = (ushort)(body[4] | (body[5] << 8))
                    });
                    continue;
                }

                if (type == DrawAsk)
                {
                    Enqueue(InboxDrawAsk, default);
                    continue;
                }

                if (type == DrawAnswer && body != null && body.Length >= 1)
                {
                    Enqueue(body[0] != 0 ? InboxDrawYes : InboxDrawNo, default);
                    continue;
                }

                if (type == Resign)
                    Enqueue(InboxResign, default);
            }
        }

        bool ReadOne(out byte type, out byte[] body)
        {
            type = 0;
            body = null;
            var head = new byte[3];
            if (!ReadExact(head, 3))
                return false;
            type = head[0];
            var length = head[1] | (head[2] << 8);
            if (length < 0 || length > 32)
                return false;
            if (length == 0)
                return true;
            body = new byte[length];
            return ReadExact(body, length);
        }

        bool ReadExact(byte[] buffer, int count)
        {
            var stream = _tcp != null ? _tcp.GetStream() : null;
            if (stream == null)
                return false;
            var got = 0;
            while (got < count && _run)
            {
                int read;
                try
                {
                    read = stream.Read(buffer, got, count - got);
                }
                catch (Exception)
                {
                    return false;
                }

                if (read <= 0)
                    return false;
                got += read;
            }

            return got == count;
        }

        void Send(byte type, byte[] body)
        {
            var length = body == null ? 0 : body.Length;
            var packet = new byte[3 + length];
            packet[0] = type;
            packet[1] = (byte)(length & 255);
            packet[2] = (byte)((length >> 8) & 255);
            if (length > 0)
                Buffer.BlockCopy(body, 0, packet, 3, length);
            lock (_write)
            {
                var stream = _tcp != null && _tcp.Connected ? _tcp.GetStream() : null;
                if (stream == null)
                    return;
                try
                {
                    stream.Write(packet, 0, packet.Length);
                }
                catch (Exception)
                {
                    Fail("对手离开了");
                }
            }
        }

        void Enqueue(byte kind, Packed move)
        {
            lock (_gate)
            {
                _inbox.Enqueue(new Inbox
                {
                    Kind = kind,
                    Move = move
                });
            }
        }

        static byte[] PackSeed(int seed)
        {
            return new byte[]
            {
                (byte)(seed & 255),
                (byte)((seed >> 8) & 255),
                (byte)((seed >> 16) & 255),
                (byte)((seed >> 24) & 255)
            };
        }

        bool TryTakeSeed(byte[] body)
        {
            if (body == null || body.Length < 4)
                return false;
            var seed = body[0] | (body[1] << 8) | (body[2] << 16) | (body[3] << 24);
            if (seed < 1)
                return false;
            lock (_gate)
                _dealSeed = seed;
            return true;
        }

        void Fail(string message)
        {
            lock (_gate)
            {
                if (_failed)
                    return;
                _failed = true;
                _failMessage = message;
                _ready = false;
                if (!string.IsNullOrEmpty(message)
                    && (message.IndexOf("对手", StringComparison.Ordinal) >= 0
                        || message.IndexOf("离开", StringComparison.Ordinal) >= 0))
                    _peerAbandoned = true;
            }
        }

        void StopListener()
        {
            try
            {
                if (_listener != null)
                    _listener.Stop();
            }
            catch (Exception)
            {
            }

            _listener = null;
        }

        void CloseAll()
        {
            try
            {
                if (_tcp != null)
                    _tcp.Close();
            }
            catch (Exception)
            {
            }

            StopListener();

            try
            {
                if (_udp != null)
                    _udp.Close();
            }
            catch (Exception)
            {
            }

            _tcp = null;
            _udp = null;
        }
    }
}
