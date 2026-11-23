using System.Text;

namespace SmallGames
{
    /// <summary>玩家昵称：设置里可改，联机前若为空会弹窗填写。</summary>
    public static class PlayerNickname
    {
        public const int MaxLength = 8;

        public static string Current
        {
            get
            {
                var data = SettingsRepository.Current;
                return data == null ? string.Empty : Sanitize(data.Nickname);
            }
        }

        public static bool HasValue
        {
            get { return !string.IsNullOrEmpty(Current); }
        }

        public static void Set(string raw)
        {
            if (SettingsRepository.Current == null)
                SettingsRepository.Load();
            SettingsRepository.Current.Nickname = Sanitize(raw);
            SettingsRepository.Save();
        }

        public static string Normalize(string raw)
        {
            return Sanitize(raw);
        }

        public static string Sanitize(string raw)
        {
            if (string.IsNullOrEmpty(raw))
                return string.Empty;
            var trimmed = raw.Trim();
            if (trimmed.Length == 0)
                return string.Empty;
            var sb = new StringBuilder(MaxLength);
            for (var i = 0; i < trimmed.Length && sb.Length < MaxLength; i++)
            {
                var c = trimmed[i];
                if (c == '\n' || c == '\r' || c == '\t')
                    continue;
                if (c == '"' || c == '\\')
                    continue;
                sb.Append(c);
            }

            return sb.ToString();
        }

        public static string DisplayOrDefault(string name, string fallback)
        {
            var clean = Sanitize(name);
            return string.IsNullOrEmpty(clean) ? fallback : clean;
        }
    }
}
