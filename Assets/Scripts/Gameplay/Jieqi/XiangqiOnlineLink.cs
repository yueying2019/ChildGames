using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEngine;

namespace SmallGames
{
    /// <summary>
    /// 公网中继联机。用 TcpClient 做 WebSocket，避免 Unity ClientWebSocket 在部分平台连不上。
    /// 匹配：没人在等就建房，有人则加入。
    /// </summary>
    public sealed class XiangqiOnlineLink : IXiangqiPeerLink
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

        public const byte InboxMove = XiangqiLanLink.InboxMove;
        public const byte InboxDrawAsk = XiangqiLanLink.InboxDrawAsk;
        public const byte InboxDrawYes = XiangqiLanLink.InboxDrawYes;
        public const byte InboxDrawNo = XiangqiLanLink.InboxDrawNo;
        public const byte InboxResign = XiangqiLanLink.InboxResign;

        const byte Hello = 1;
        const byte Move = 2;
        const byte Bye = 3;
        const byte DrawAsk = 4;
        const byte DrawAnswer = 5;
        const byte Resign = 6;
        const byte Heartbeat = 7;

        const int PingEveryMs = 3000;
        const int PeerHbEveryMs = 3000;
        const int PeerTimeoutMs = 15000;
        const int ServerTimeoutMs = 20000;

        readonly object _gate = new object();
        readonly Queue<Inbox> _inbox = new Queue<Inbox>(32);
        readonly Queue<string> _outbox = new Queue<string>(32);
        readonly System.Random _rng = new System.Random();

        XiangqiLanKind _kind;
        int _dealSeed;
        string _localName;
        string _peerName;
        bool _isHost;
        bool _paired;
        bool _ready;
        bool _failed;
        bool _peerAbandoned;
        string _failMessage;
        bool _run;
        Thread _thread;
        TcpClient _tcp;
        NetworkStream _stream;
        int _lastPeerAlive;
        int _lastServerPong;
        int _nextPingAt;
        int _nextPeerHbAt;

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

        public string PeerName
        {
            get
            {
                lock (_gate)
                    return _peerName ?? string.Empty;
            }
        }

        public string LocalName
        {
            get
            {
                lock (_gate)
                    return _localName ?? string.Empty;
            }
        }

        /// <param name="dealSeed">若匹配为房主则用此种子发 Hello；技能象棋可传 1。</param>
        public bool Start(XiangqiLanKind kind, int dealSeed, string nickname)
        {
            if (!CanUse())
                return false;
            if (string.IsNullOrEmpty(XiangqiOnlineConfig.Host))
            {
                Fail("未配置服务器地址");
                return false;
            }

            _kind = kind;
            _dealSeed = dealSeed < 1 ? 1 : dealSeed;
            _localName = PlayerNickname.Sanitize(nickname);
            if (string.IsNullOrEmpty(_localName))
                _localName = "棋友";
            _peerName = string.Empty;
            _run = true;
            _thread = new Thread(Loop);
            _thread.IsBackground = true;
            _thread.Start();
            return true;
        }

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
            QueuePacket(Move, body);
        }

        public void SendDrawAsk()
        {
            QueuePacket(DrawAsk, null);
        }

        public void SendDrawAnswer(bool agree)
        {
            QueuePacket(DrawAnswer, new byte[] { agree ? (byte)1 : (byte)0 });
        }

        public void SendResign()
        {
            QueuePacket(Resign, null);
        }

        public void Dispose()
        {
            _run = false;
            try
            {
                if (_stream != null)
                    WriteTextFrame("{\"op\":\"fwd\",\"packet\":{\"t\":" + Bye + "}}");
            }
            catch (Exception)
            {
            }

            try
            {
                if (_tcp != null)
                    _tcp.Close();
            }
            catch (Exception)
            {
            }

            if (_thread != null)
            {
                try
                {
                    _thread.Join(500);
                }
                catch (Exception)
                {
                }

                _thread = null;
            }

            _stream = null;
            _tcp = null;
        }

        public static bool CanUse()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            return false;
#else
            return Application.platform != RuntimePlatform.WebGLPlayer;
#endif
        }

        void Loop()
        {
            try
            {
                _tcp = new TcpClient();
                var connect = _tcp.BeginConnect(XiangqiOnlineConfig.Host, XiangqiOnlineConfig.Port, null, null);
                if (!connect.AsyncWaitHandle.WaitOne(8000))
                {
                    Fail("连不上服务器(超时)");
                    return;
                }

                _tcp.EndConnect(connect);
                _tcp.NoDelay = true;
                _tcp.ReceiveTimeout = 0;
                _stream = _tcp.GetStream();
                if (!DoHandshake())
                {
                    Fail("连不上服务器(握手失败)");
                    return;
                }

                var find = "{\"op\":\"find\",\"kind\":" + (_kind == XiangqiLanKind.Jieqi ? 1 : 0)
                    + ",\"name\":\"" + JsonEscape(_localName) + "\"}";
                WriteTextFrame(find);
                var now = Environment.TickCount;
                _lastServerPong = now;
                _nextPingAt = unchecked(now + PingEveryMs);

                while (_run && _tcp.Connected)
                {
                    now = Environment.TickCount;
                    TickKeepAlive(now);
                    if (_failed)
                        return;

                    FlushOutbox();
                    if (!_stream.DataAvailable)
                    {
                        Thread.Sleep(40);
                        continue;
                    }

                    if (!TryReadTextFrame(out var text))
                    {
                        if (_run)
                            FailPeerOrNet("服务器断开");
                        return;
                    }

                    if (!string.IsNullOrEmpty(text))
                        HandleServer(text);
                    if (_failed)
                        return;
                }

                if (_run)
                    FailPeerOrNet("连接断了");
            }
            catch (Exception ex)
            {
                if (_run)
                    Fail("连不上服务器(" + ShortError(ex) + ")");
            }
        }

        void TickKeepAlive(int now)
        {
            if (unchecked(now - _nextPingAt) >= 0)
            {
                _nextPingAt = unchecked(now + PingEveryMs);
                try
                {
                    WriteTextFrame("{\"op\":\"ping\"}");
                }
                catch (Exception)
                {
                    FailPeerOrNet("连接断了");
                    return;
                }
            }

            if (unchecked(now - _lastServerPong) > ServerTimeoutMs)
            {
                Fail("连接断了");
                return;
            }

            bool paired;
            lock (_gate)
                paired = _paired;
            if (!paired)
                return;

            if (unchecked(now - _nextPeerHbAt) >= 0)
            {
                _nextPeerHbAt = unchecked(now + PeerHbEveryMs);
                QueuePacket(Heartbeat, null);
            }

            if (unchecked(now - _lastPeerAlive) > PeerTimeoutMs)
                FailPeer("对手掉线了");
        }

        void MarkPeerAlive()
        {
            _lastPeerAlive = Environment.TickCount;
        }

        void FailPeerOrNet(string message)
        {
            bool paired;
            lock (_gate)
                paired = _paired;
            if (paired)
                FailPeer(message.IndexOf("对手", StringComparison.Ordinal) >= 0 ? message : "对手离开了");
            else
                Fail(message);
        }

        bool DoHandshake()
        {
            var keyBytes = new byte[16];
            _rng.NextBytes(keyBytes);
            var key = Convert.ToBase64String(keyBytes);
            var req =
                "GET / HTTP/1.1\r\n" +
                "Host: " + XiangqiOnlineConfig.Host + ":" + XiangqiOnlineConfig.Port + "\r\n" +
                "Upgrade: websocket\r\n" +
                "Connection: Upgrade\r\n" +
                "Sec-WebSocket-Key: " + key + "\r\n" +
                "Sec-WebSocket-Version: 13\r\n" +
                "\r\n";
            var bytes = Encoding.ASCII.GetBytes(req);
            _stream.Write(bytes, 0, bytes.Length);
            _stream.Flush();

            var response = ReadHttpHeaders(8000);
            return response != null && response.IndexOf("101", StringComparison.Ordinal) >= 0;
        }

        string ReadHttpHeaders(int timeoutMs)
        {
            var buffer = new byte[1];
            var sb = new StringBuilder(256);
            var deadline = unchecked(Environment.TickCount + timeoutMs);
            while (_run && unchecked(deadline - Environment.TickCount) > 0)
            {
                if (!_stream.DataAvailable)
                {
                    Thread.Sleep(10);
                    continue;
                }

                var n = _stream.Read(buffer, 0, 1);
                if (n <= 0)
                    return null;
                sb.Append((char)buffer[0]);
                if (sb.Length >= 4)
                {
                    var t = sb.ToString();
                    if (t.EndsWith("\r\n\r\n"))
                        return t;
                }

                if (sb.Length > 4096)
                    return null;
            }

            return null;
        }

        void WriteTextFrame(string text)
        {
            var payload = Encoding.UTF8.GetBytes(text);
            var mask = new byte[4];
            _rng.NextBytes(mask);
            byte[] header;
            if (payload.Length < 126)
            {
                header = new byte[2];
                header[0] = 0x81;
                header[1] = (byte)(0x80 | payload.Length);
            }
            else if (payload.Length <= 65535)
            {
                header = new byte[4];
                header[0] = 0x81;
                header[1] = 0x80 | 126;
                header[2] = (byte)((payload.Length >> 8) & 255);
                header[3] = (byte)(payload.Length & 255);
            }
            else
            {
                throw new IOException("frame too large");
            }

            var frame = new byte[header.Length + 4 + payload.Length];
            Buffer.BlockCopy(header, 0, frame, 0, header.Length);
            Buffer.BlockCopy(mask, 0, frame, header.Length, 4);
            for (var i = 0; i < payload.Length; i++)
                frame[header.Length + 4 + i] = (byte)(payload[i] ^ mask[i & 3]);
            lock (_gate)
            {
                if (_stream == null)
                    return;
                _stream.Write(frame, 0, frame.Length);
                _stream.Flush();
            }
        }

        bool TryReadTextFrame(out string text)
        {
            text = null;
            var h0 = ReadExact(1);
            if (h0 == null)
                return false;
            var h1 = ReadExact(1);
            if (h1 == null)
                return false;
            var opcode = (byte)(h0[0] & 0x0F);
            var masked = (h1[0] & 0x80) != 0;
            var len = h1[0] & 0x7F;
            if (len == 126)
            {
                var ext = ReadExact(2);
                if (ext == null)
                    return false;
                len = (ext[0] << 8) | ext[1];
            }
            else if (len == 127)
            {
                var ext = ReadExact(8);
                if (ext == null)
                    return false;
                // 中继消息很短，超大帧直接失败。
                if (ext[0] != 0 || ext[1] != 0 || ext[2] != 0 || ext[3] != 0)
                    return false;
                len = (ext[4] << 24) | (ext[5] << 16) | (ext[6] << 8) | ext[7];
            }

            byte[] mask = null;
            if (masked)
            {
                mask = ReadExact(4);
                if (mask == null)
                    return false;
            }

            var payload = len > 0 ? ReadExact(len) : Array.Empty<byte>();
            if (len > 0 && payload == null)
                return false;
            if (masked && payload != null)
            {
                for (var i = 0; i < payload.Length; i++)
                    payload[i] = (byte)(payload[i] ^ mask[i & 3]);
            }

            if (opcode == 0x8)
                return false;
            if (opcode == 0x9)
            {
                WriteControlFrame(0x8A, payload);
                return true;
            }

            if (opcode != 0x1)
                return true;
            text = Encoding.UTF8.GetString(payload ?? Array.Empty<byte>());
            return true;
        }

        void WriteControlFrame(byte first, byte[] payload)
        {
            payload = payload ?? Array.Empty<byte>();
            if (payload.Length > 125)
                return;
            var mask = new byte[4];
            _rng.NextBytes(mask);
            var frame = new byte[2 + 4 + payload.Length];
            frame[0] = first;
            frame[1] = (byte)(0x80 | payload.Length);
            Buffer.BlockCopy(mask, 0, frame, 2, 4);
            for (var i = 0; i < payload.Length; i++)
                frame[6 + i] = (byte)(payload[i] ^ mask[i & 3]);
            lock (_gate)
            {
                if (_stream == null)
                    return;
                _stream.Write(frame, 0, frame.Length);
                _stream.Flush();
            }
        }

        byte[] ReadExact(int count)
        {
            var buffer = new byte[count];
            var got = 0;
            var deadline = unchecked(Environment.TickCount + 15000);
            while (got < count && _run)
            {
                if (!_stream.DataAvailable)
                {
                    if (unchecked(deadline - Environment.TickCount) <= 0)
                        return null;
                    Thread.Sleep(10);
                    continue;
                }

                int n;
                try
                {
                    n = _stream.Read(buffer, got, count - got);
                }
                catch (Exception)
                {
                    return null;
                }

                if (n <= 0)
                    return null;
                got += n;
            }

            return got == count ? buffer : null;
        }

        void HandleServer(string text)
        {
            if (string.IsNullOrEmpty(text))
                return;
            if (text.IndexOf("\"op\":\"pong\"", StringComparison.Ordinal) >= 0)
            {
                _lastServerPong = Environment.TickCount;
                return;
            }

            if (text.IndexOf("\"op\":\"wait\"", StringComparison.Ordinal) >= 0)
                return;
            if (text.IndexOf("\"op\":\"paired\"", StringComparison.Ordinal) >= 0)
            {
                var host = text.IndexOf("\"role\":\"host\"", StringComparison.Ordinal) >= 0;
                var peer = ReadJsonString(text, "peer");
                var now = Environment.TickCount;
                lock (_gate)
                {
                    _isHost = host;
                    _paired = true;
                    if (!string.IsNullOrEmpty(peer))
                        _peerName = peer;
                }

                _lastPeerAlive = now;
                _nextPeerHbAt = unchecked(now + PeerHbEveryMs);
                _lastServerPong = now;

                if (host)
                {
                    var seed = PackSeed(_dealSeed);
                    QueuePacket(Hello, seed);
                    lock (_gate)
                        _ready = true;
                }

                return;
            }

            if (text.IndexOf("\"op\":\"peer_left\"", StringComparison.Ordinal) >= 0)
            {
                FailPeer("对手离开了");
                return;
            }

            if (text.IndexOf("\"op\":\"error\"", StringComparison.Ordinal) >= 0)
            {
                Fail("匹配失败");
                return;
            }

            if (text.IndexOf("\"op\":\"fwd\"", StringComparison.Ordinal) < 0)
                return;

            if (!TryParseFwdPacket(text, out var type, out var body))
                return;

            MarkPeerAlive();

            if (type == Heartbeat)
                return;

            if (type == Bye)
            {
                FailPeer("对手离开了");
                return;
            }

            if (type == Hello)
            {
                if (!TryTakeSeed(body))
                {
                    Fail("开局对不上");
                    return;
                }

                lock (_gate)
                    _ready = true;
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
                return;
            }

            if (type == DrawAsk)
            {
                Enqueue(InboxDrawAsk, default);
                return;
            }

            if (type == DrawAnswer && body != null && body.Length >= 1)
            {
                Enqueue(body[0] != 0 ? InboxDrawYes : InboxDrawNo, default);
                return;
            }

            if (type == Resign)
                Enqueue(InboxResign, default);
        }

        static bool TryParseFwdPacket(string text, out byte type, out byte[] body)
        {
            type = 0;
            body = null;
            var tKey = text.IndexOf("\"t\":", StringComparison.Ordinal);
            if (tKey < 0)
                return false;
            var i = tKey + 4;
            while (i < text.Length && (text[i] == ' ' || text[i] == '\"'))
                i++;
            var start = i;
            while (i < text.Length && text[i] >= '0' && text[i] <= '9')
                i++;
            if (start == i)
                return false;
            type = (byte)int.Parse(text.Substring(start, i - start));

            var bKey = text.IndexOf("\"b\":\"", StringComparison.Ordinal);
            if (bKey < 0)
                return true;
            var bStart = bKey + 5;
            var bEnd = text.IndexOf('\"', bStart);
            if (bEnd <= bStart)
                return true;
            try
            {
                body = Convert.FromBase64String(text.Substring(bStart, bEnd - bStart));
            }
            catch (Exception)
            {
                return false;
            }

            return true;
        }

        void QueuePacket(byte type, byte[] body)
        {
            var b = body == null || body.Length == 0
                ? ""
                : Convert.ToBase64String(body);
            var json = body == null || body.Length == 0
                ? "{\"op\":\"fwd\",\"packet\":{\"t\":" + type + "}}"
                : "{\"op\":\"fwd\",\"packet\":{\"t\":" + type + ",\"b\":\"" + b + "\"}}";
            lock (_gate)
                _outbox.Enqueue(json);
        }

        void FlushOutbox()
        {
            while (true)
            {
                string json;
                lock (_gate)
                {
                    if (_outbox.Count == 0)
                        return;
                    json = _outbox.Dequeue();
                }

                try
                {
                    WriteTextFrame(json);
                }
                catch (Exception)
                {
                    FailPeerOrNet("对手离开了");
                    return;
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

        static string ShortError(Exception ex)
        {
            if (ex == null || string.IsNullOrEmpty(ex.Message))
                return "异常";
            var msg = ex.Message;
            if (msg.Length > 40)
                msg = msg.Substring(0, 40);
            return msg;
        }

        static string JsonEscape(string value)
        {
            if (string.IsNullOrEmpty(value))
                return string.Empty;
            return value.Replace("\\", string.Empty).Replace("\"", string.Empty);
        }

        static string ReadJsonString(string text, string key)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(key))
                return string.Empty;
            var token = "\"" + key + "\":\"";
            var start = text.IndexOf(token, StringComparison.Ordinal);
            if (start < 0)
                return string.Empty;
            start += token.Length;
            var end = text.IndexOf('\"', start);
            if (end <= start)
                return string.Empty;
            return text.Substring(start, end - start);
        }

        void FailPeer(string message)
        {
            lock (_gate)
            {
                if (_failed)
                    return;
                _failed = true;
                _peerAbandoned = true;
                _failMessage = message;
                _ready = false;
            }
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
            }
        }
    }
}
