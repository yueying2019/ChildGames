using System;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using UnityEngine;

namespace SmallGames
{
    /// <summary>局域网公告用的端口，以及本机局域网地址。安卓上顺便拿组播锁，否则收不到广播。</summary>
    public static class XiangqiLanNet
    {
        public const int TcpPort = 27710;
        public const int UdpPort = 27711;
        /// <summary>加入方临时监听，等房主回拨。避开房主常用的 TCP 口。</summary>
        public const int GuestListenPort = 27712;

        static int _locks;
        static AndroidJavaObject _multicast;

        public static string LocalIp()
        {
            string fallback = null;
            string preferred = null;
            try
            {
                var nics = NetworkInterface.GetAllNetworkInterfaces();
                for (var i = 0; i < nics.Length; i++)
                {
                    var nic = nics[i];
                    if (nic.OperationalStatus != OperationalStatus.Up)
                        continue;
                    if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                        continue;
                    if (IsVirtualNic(nic.Name) || IsVirtualNic(nic.Description))
                        continue;
                    var addresses = nic.GetIPProperties().UnicastAddresses;
                    for (var a = 0; a < addresses.Count; a++)
                    {
                        var ip = addresses[a].Address;
                        if (ip.AddressFamily != AddressFamily.InterNetwork)
                            continue;
                        var text = ip.ToString();
                        if (text.StartsWith("127."))
                            continue;
                        if (IsHotspotHost(text))
                            return text;
                        if (IsPrivate(text))
                        {
                            if (preferred == null)
                                preferred = text;
                            continue;
                        }

                        if (fallback == null)
                            fallback = text;
                    }
                }
            }
            catch (Exception)
            {
            }

            return preferred ?? fallback ?? "";
        }

        /// <summary>开房间和搜索都要调用。成对释放，最后一次才放下组播锁。</summary>
        public static void AcquireWifi()
        {
            _locks++;
            if (_locks != 1)
                return;
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
                using (var wifi = activity.Call<AndroidJavaObject>("getSystemService", "wifi"))
                {
                    _multicast = wifi.Call<AndroidJavaObject>("createMulticastLock", "xiangqi-lan");
                    _multicast.Call("setReferenceCounted", false);
                    _multicast.Call("acquire");
                }
            }
            catch (Exception)
            {
                _multicast = null;
            }
#endif
        }

        public static void ReleaseWifi()
        {
            if (_locks <= 0)
                return;
            _locks--;
            if (_locks > 0)
                return;
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                if (_multicast != null)
                {
                    _multicast.Call("release");
                    _multicast.Dispose();
                }
            }
            catch (Exception)
            {
            }
            _multicast = null;
#endif
        }

        public static Socket OpenUdp()
        {
            var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.Broadcast, true);
            socket.Bind(new IPEndPoint(IPAddress.Any, UdpPort));
            socket.Blocking = false;
            return socket;
        }

        public static bool TryParseIp(string text, out IPAddress address)
        {
            address = null;
            if (string.IsNullOrEmpty(text))
                return false;
            return IPAddress.TryParse(text, out address)
                && address.AddressFamily == AddressFamily.InterNetwork;
        }

        /// <summary>公告包：玩法标签 + '1' + 本机 IPv4。技能 SXQ1，揭棋 JQX1。</summary>
        public static byte[] MakeBeacon(XiangqiLanKind kind)
        {
            var body = new byte[8];
            WriteTag(kind, body, 0, (byte)'1');
            TryWriteIp(LocalIp(), body, 4);
            return body;
        }

        public static byte[] MakeQuery(XiangqiLanKind kind)
        {
            var body = new byte[4];
            WriteTag(kind, body, 0, (byte)'?');
            return body;
        }

        /// <summary>加入请求：玩法标签 + '>' + 监听端口（小端）。房主按包的来源 IP 回拨。</summary>
        public static byte[] MakeJoinAsk(XiangqiLanKind kind, int port)
        {
            var body = new byte[6];
            WriteTag(kind, body, 0, (byte)'>');
            body[4] = (byte)(port & 255);
            body[5] = (byte)((port >> 8) & 255);
            return body;
        }

        public static bool TryReadBeaconIp(XiangqiLanKind kind, byte[] buffer, int size, out string ip)
        {
            ip = null;
            if (!MatchTag(kind, buffer, size, (byte)'1') || size < 8)
                return false;
            ip = buffer[4] + "." + buffer[5] + "." + buffer[6] + "." + buffer[7];
            return !ip.StartsWith("0.0.0.") && IsPrivate(ip);
        }

        public static bool TryReadJoinAsk(XiangqiLanKind kind, byte[] buffer, int size, out int port)
        {
            port = 0;
            if (!MatchTag(kind, buffer, size, (byte)'>') || size < 6)
                return false;
            port = buffer[4] | (buffer[5] << 8);
            return port > 0 && port < 65536;
        }

        public static bool MatchTag(XiangqiLanKind kind, byte[] buffer, int size, byte mark)
        {
            if (buffer == null || size < 4)
                return false;
            if (buffer[3] != mark)
                return false;
            if (kind == XiangqiLanKind.Jieqi)
                return buffer[0] == (byte)'J' && buffer[1] == (byte)'Q' && buffer[2] == (byte)'X';
            return buffer[0] == (byte)'S' && buffer[1] == (byte)'X' && buffer[2] == (byte)'Q';
        }

        static void WriteTag(XiangqiLanKind kind, byte[] dest, int offset, byte mark)
        {
            if (kind == XiangqiLanKind.Jieqi)
            {
                dest[offset] = (byte)'J';
                dest[offset + 1] = (byte)'Q';
                dest[offset + 2] = (byte)'X';
            }
            else
            {
                dest[offset] = (byte)'S';
                dest[offset + 1] = (byte)'X';
                dest[offset + 2] = (byte)'Q';
            }

            dest[offset + 3] = mark;
        }

        static bool TryWriteIp(string text, byte[] dest, int offset)
        {
            if (string.IsNullOrEmpty(text) || dest == null || offset + 4 > dest.Length)
                return false;
            var parts = text.Split('.');
            if (parts.Length != 4)
                return false;
            for (var i = 0; i < 4; i++)
            {
                int value;
                if (!int.TryParse(parts[i], out value) || value < 0 || value > 255)
                    return false;
                dest[offset + i] = (byte)value;
            }

            return true;
        }

        static bool IsHotspotHost(string text)
        {
            return text.StartsWith("192.168.43.") || text.StartsWith("192.168.137.");
        }

        static bool IsVirtualNic(string name)
        {
            if (string.IsNullOrEmpty(name))
                return false;
            var lower = name.ToLowerInvariant();
            return lower.Contains("virtual")
                || lower.Contains("vmware")
                || lower.Contains("vbox")
                || lower.Contains("hyper-v")
                || lower.Contains("vethernet")
                || lower.Contains("docker")
                || lower.Contains("wsl")
                || lower.Contains("loopback")
                || lower.Contains("tap-")
                || lower.Contains("bluetooth");
        }

        static bool IsPrivate(string text)
        {
            if (text.StartsWith("10.") || text.StartsWith("192.168."))
                return true;
            if (!text.StartsWith("172."))
                return false;
            var dot = text.IndexOf('.', 4);
            if (dot < 0)
                return false;
            var second = text.Substring(4, dot - 4);
            int value;
            if (!int.TryParse(second, out value))
                return false;
            return value >= 16 && value <= 31;
        }
    }
}
