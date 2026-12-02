using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;

namespace GlobalDesk {
    internal static class SshSession {
        public static bool IsServer(Device d) {
            return d != null && String.Equals(d.Protocol,"SSH",StringComparison.OrdinalIgnoreCase);
        }
        public static string Address(string input) {
            string host=input ?? "";
            IPAddress ip;
            if (IPAddress.TryParse(host,out ip)) return ip.ToString();
            if (host.Length > 253 || !Regex.IsMatch(host,@"\A[A-Za-z0-9_][A-Za-z0-9._-]*\z") ||
                Uri.CheckHostName(host)!=UriHostNameType.Dns) throw new ArgumentException("请填写服务器的 IP 或域名。");
            return host;
        }
        public static void Validate(Device d) {
            Address(d.Host);
            string user=d.User ?? "";
            if (user.Length>256 || (user.Length>0 && !Regex.IsMatch(user,@"\A[A-Za-z0-9_][A-Za-z0-9._+@-]*\z")))
                throw new ArgumentException("请填写有效的 SSH 登录账号。");
            string key=d.IdentityFile;
            if (!String.IsNullOrEmpty(key) && (!Regex.IsMatch(key,@"\A[A-Za-z]:[\\/]") ||
                key.IndexOfAny(Path.GetInvalidPathChars())>=0 || key.EndsWith("\\") || key.EndsWith("/")))
                throw new ArgumentException("请通过「选择密钥」指定本机私钥文件。");
        }
        // Preserve Windows path separators and allow quoted paths with spaces.
        // This is an argument importer only; never execute the pasted command.
        static string[] SplitCommand(string line) {
            var args=new List<string>();var token=new System.Text.StringBuilder();char quote='\0';bool active=false;
            foreach(char c in line){
                if(quote!='\0'){
                    if(c==quote)quote='\0';else token.Append(c);
                }else if(c=='"'||c=='\''){quote=c;active=true;}
                else if(c==' '||c=='\t'){
                    if(active){args.Add(token.ToString());token.Clear();active=false;}
                }else{token.Append(c);active=true;}
            }
            if(quote!='\0')throw new FormatException("SSH 命令中的引号未闭合。");
            if(active)args.Add(token.ToString());return args.ToArray();
        }
        public static Device Parse(string text) {
            const string usage="请粘贴单行 SSH 登录命令，例如 ssh -p 2222 -i \"C:\\keys\\server.key\" user@example.com。";
            string line=(text ?? "").Trim();
            if (line.Length==0 || line.Length>2048 || line.Any(c=>Char.IsControl(c) && c!='\t'))
                throw new FormatException(usage);
            var args=SplitCommand(line);
            if (!String.Equals(args[0],"ssh",StringComparison.OrdinalIgnoreCase)) throw new FormatException(usage);
            string target=null, login=null, identity=null;
            int? port=null;
            for (int i=1;i<args.Length;i++) {
                string arg=args[i];
                if (arg.StartsWith("-p",StringComparison.Ordinal) || arg.StartsWith("-l",StringComparison.Ordinal) || arg.StartsWith("-i",StringComparison.Ordinal)) {
                    string value=arg.Substring(2);
                    if (value.Length==0 && ++i<args.Length) value=args[i];
                    if (value.Length==0) throw new FormatException(usage);
                    if (arg[1]=='i') {
                        if(identity!=null)throw new FormatException(usage);
                        identity=value;
                    } else if (arg[1]=='l') {
                        if (login!=null) throw new FormatException(usage);
                        login=value;
                    } else {
                        int parsed;
                        if (port.HasValue || !Int32.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out parsed) || parsed<1 || parsed>65535)
                            throw new FormatException("SSH 端口必须在 1 到 65535 之间。");
                        port=parsed;
                    }
                } else {
                    if (arg.StartsWith("-") || target!=null) throw new FormatException(usage);
                    target=arg;
                }
            }
            if (target==null) throw new FormatException(usage);
            int at=target.LastIndexOf('@');
            if (at>=0) {
                if (login!=null || at==0) throw new FormatException(usage);
                login=target.Substring(0,at);target=target.Substring(at+1);
            }
            string host=Address(target);
            var device=new Device {Protocol="SSH",Host=host,Port=port??22,User=login??"",IdentityFile=identity,Name=host.Length<=100?host:"Linux 服务器"};
            Validate(device);
            return device;
        }
        public static ProcessStartInfo StartInfo(Device d) {
            Validate(d);
            string system=Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"Sysnative") : Environment.SystemDirectory;
            string exe=Path.Combine(system,"OpenSSH","ssh.exe");
            if (!File.Exists(exe)) throw new FileNotFoundException("请在 Windows「可选功能」中安装 OpenSSH 客户端，再点「打开 SSH 终端」。");
            var args=new List<string>{"-p",d.Port.ToString(CultureInfo.InvariantCulture)};
            if (!String.IsNullOrEmpty(d.User)) {args.Add("-l");args.Add(d.User);}
            if (!String.IsNullOrEmpty(d.IdentityFile)) {
                if (!File.Exists(d.IdentityFile)) throw new FileNotFoundException("找不到已选的私钥文件，请编辑设备后重新选择。");
                args.Add("-o");args.Add("IdentitiesOnly=yes");
                args.Add("-i");args.Add("\""+d.IdentityFile+"\"");
            }
            args.Add("--");args.Add(Address(d.Host));
            return new ProcessStartInfo(exe,String.Join(" ",args)){UseShellExecute=false,CreateNoWindow=false};
        }
    }
}
