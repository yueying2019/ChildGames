namespace SmallGames
{
    /// <summary>公网中继地址。买好阿里云后把 <see cref="Host"/> 改成公网 IP。</summary>
    public static class XiangqiOnlineConfig
    {
        /// <summary>中继主机。阿里云轻量公网 IP。</summary>
        public const string Host = "101.201.141.194";

        public const int Port = 8080;

        public static string WebSocketUrl
        {
            get { return "ws://" + Host + ":" + Port; }
        }
    }
}
