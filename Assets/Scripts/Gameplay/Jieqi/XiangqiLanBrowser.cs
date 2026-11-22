using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace SmallGames
{
    /// <summary>
    /// 在选关页搜索同一 Wi-Fi 或热点里的象棋房间。
    /// 收到的包在后台线程入队，界面只在主线程 <see cref="Poll"/>。
    /// </summary>
    public sealed class XiangqiLanBrowser : IDisposable
    {
        const int StaleMs = 2500;

        static string _pendingHost;
        static XiangqiLanKind _pendingKind;

        readonly XiangqiLanKind _kind;
        readonly List<string> _ips = new List<string>(8);
        readonly List<int> _seen = new List<int>(8);
        readonly object _gate = new object();
        readonly byte[] _query;

        Socket _udp;
        Thread _thread;
        bool _run;
        string _freshIp;
        int _freshTick;

        public XiangqiLanBrowser(XiangqiLanKind kind)
        {
            _kind = kind;
            _query = XiangqiLanNet.MakeQuery(kind);
        }

        public static void QueueJoin(string ip, XiangqiLanKind kind)
        {
            _pendingHost = ip;
            _pendingKind = kind;
        }

        public static string TakeJoin(XiangqiLanKind kind)
        {
            if (_pendingKind != kind)
                return null;
            var ip = _pendingHost;
            _pendingHost = null;
            return ip;
        }

        public int Count
        {
            get { return _ips.Count; }
        }

        public bool TryGet(int index, out string ip)
        {
            ip = null;
            if (index < 0 || index >= _ips.Count)
                return false;
            ip = _ips[index];
            return true;
        }

        public bool Start()
        {
            if (_run)
                return true;
            try
            {
                XiangqiLanNet.AcquireWifi();
                _udp = XiangqiLanNet.OpenUdp();
            }
            catch (Exception)
            {
                XiangqiLanNet.ReleaseWifi();
                return false;
            }

            _run = true;
            _thread = new Thread(Loop);
            _thread.IsBackground = true;
            _thread.Start();
            return true;
        }

        /// <summary>主线程调用。列表有变化时返回 true，选关页再刷新格子。</summary>
        public bool Poll()
        {
            string ip = null;
            var tick = 0;
            lock (_gate)
            {
                if (_freshIp != null)
                {
                    ip = _freshIp;
                    tick = _freshTick;
                    _freshIp = null;
                }
            }

            var changed = false;
            if (ip != null)
                changed = Touch(ip, tick);

            var now = Environment.TickCount;
            for (var i = _ips.Count - 1; i >= 0; i--)
            {
                var age = unchecked(now - _seen[i]);
                if (age < StaleMs)
                    continue;
                _ips.RemoveAt(i);
                _seen.RemoveAt(i);
                changed = true;
            }

            return changed;
        }

        public void Dispose()
        {
            _run = false;
            var socket = _udp;
            _udp = null;
            if (socket != null)
            {
                try
                {
                    socket.Close();
                }
                catch (Exception)
                {
                }
            }

            if (_thread != null && _thread.IsAlive)
                _thread.Join(200);
            _thread = null;
            XiangqiLanNet.ReleaseWifi();
        }

        bool Touch(string ip, int tick)
        {
            for (var i = 0; i < _ips.Count; i++)
            {
                if (_ips[i] != ip)
                    continue;
                _seen[i] = tick;
                return false;
            }

            _ips.Add(ip);
            _seen.Add(tick);
            return true;
        }

        void Loop()
        {
            var buffer = new byte[16];
            var remote = new IPEndPoint(IPAddress.Any, 0);
            var broadcast = new IPEndPoint(IPAddress.Broadcast, XiangqiLanNet.UdpPort);
            var nextQuery = 0;
            while (_run && _udp != null)
            {
                var now = Environment.TickCount;
                if (unchecked(now - nextQuery) >= 0)
                {
                    nextQuery = unchecked(now + 500);
                    try
                    {
                        _udp.SendTo(_query, broadcast);
                    }
                    catch (Exception)
                    {
                    }
                }

                try
                {
                    if (_udp.Available <= 0)
                    {
                        Thread.Sleep(40);
                        continue;
                    }

                    EndPoint from = remote;
                    var size = _udp.ReceiveFrom(buffer, ref from);
                    if (!XiangqiLanNet.MatchTag(_kind, buffer, size, (byte)'1'))
                        continue;
                    var point = from as IPEndPoint;
                    if (point == null)
                        continue;
                    string ip;
                    if (!XiangqiLanNet.TryReadBeaconIp(_kind, buffer, size, out ip))
                        ip = point.Address.ToString();
                    lock (_gate)
                    {
                        _freshIp = ip;
                        _freshTick = Environment.TickCount;
                    }
                }
                catch (Exception)
                {
                    if (!_run)
                        return;
                    Thread.Sleep(40);
                }
            }
        }
    }
}
