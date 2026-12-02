using System;
using System.Globalization;
using System.Linq;
using System.Net;

namespace GlobalDesk {
    internal sealed class ConnectionCard {
        const string Title = "GlobalDesk 连接卡 v1";
        public readonly string Name, Host, User;
        public readonly int Port;

        public static void ValidateName(string name) {
            if (String.IsNullOrWhiteSpace(name) || name.Length > 100 || name.Any(Char.IsControl))
                throw new ArgumentException("请填写不超过 100 字的设备名称。");
        }
        public ConnectionCard(string name, string host, int port, string user) {
            ValidateName(name);
            if (String.IsNullOrWhiteSpace(host) || host.Length > 253 || host.Any(Char.IsControl) || host.Any(Char.IsWhiteSpace))
                throw new ArgumentException("请填写有效的 IP 地址或电脑名称。");
            IPAddress ip;
            if (!IPAddress.TryParse(host, out ip) && Uri.CheckHostName(host) != UriHostNameType.Dns)
                throw new ArgumentException("地址栏只填 IP 或电脑名称，端口请单独填写。");
            if (port < 1 || port > 65535) throw new ArgumentException("端口必须在 1 到 65535 之间。");
            if ((user ?? "").Any(Char.IsControl) || (user ?? "").Length > 256) throw new ArgumentException("账号无效。");
            Name = name; Host = host; User = user ?? ""; Port = port;
        }
        public override string ToString() {
            return String.Join("\r\n", Title, "电脑：" + Name, "地址：" + Host,
                "端口：" + Port.ToString(CultureInfo.InvariantCulture), "账号：" + User);
        }
        public static ConnectionCard Parse(string text) {
            const string invalid = "请在被连接的电脑点击「复制连接信息」，再粘贴完整的 GlobalDesk 连接卡。";
            if (String.IsNullOrWhiteSpace(text) || text.Length > 2048) throw new FormatException(invalid);
            string[] lines = text.Trim().Replace("\r\n", "\n").Split('\n');
            if (lines.Length != 5 || lines[0].Trim() != Title) throw new FormatException(invalid);
            string[] labels = {"电脑", "地址", "端口", "账号"};
            string[] values = new string[labels.Length];
            for (int i = 0; i < labels.Length; i++) {
                string line = lines[i+1].Trim();
                int split = line.IndexOfAny(new[]{'：', ':'});
                if (split < 0 || line.Substring(0, split).Trim() != labels[i]) throw new FormatException(invalid);
                values[i] = line.Substring(split+1).Trim();
            }
            int port;
            if (!Int32.TryParse(values[2], NumberStyles.None, CultureInfo.InvariantCulture, out port))
                throw new FormatException("连接卡中的端口无效。");
            return new ConnectionCard(values[0], values[1], port, values[3]);
        }
    }
}
