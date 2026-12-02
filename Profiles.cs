using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.ComponentModel;
using System.Text;
using System.Xml.Serialization;

namespace GlobalDesk {
    // Field names and the XML root are compatible with GlobalDesk 1.1 and 1.2.
    public class Device {
        public string Id = Guid.NewGuid().ToString("N");
        public string Name = "", Region = "未分组", Host = "", User = "", Protocol = "RDP", Last = "";
        public int Port = 3389;
        public string IdentityFile;
        public bool Favorite;
        public bool PromptOnConnect;
        public Device Copy() { return (Device)MemberwiseClone(); }
    }

    public sealed class Profiles {
        readonly string directory;
        internal string DataDirectory { get {return directory;} }
        readonly Action<ProcessStartInfo> launch;
        readonly XmlSerializer serializer = new XmlSerializer(typeof(List<Device>));
        public List<Device> Items { get; private set; }
        public Profiles(string directory, Action<ProcessStartInfo> launch) {
            this.directory = directory;
            this.launch = launch;
            var path = Path.Combine(directory, "devices.xml");
            if (File.Exists(path)) {
                using (var stream = File.OpenRead(path)) Items = (List<Device>)serializer.Deserialize(stream);
            } else Items = new List<Device>();
            if (Items == null || Items.Any(d => d == null) || Items.Select(d => d.Id).Distinct().Count() != Items.Count)
                throw new InvalidDataException("设备文件格式异常。请先备份并检查 devices.xml。");
        }
        public static void Validate(Device d) {
            if (d.Protocol == QuickAssist.Protocol) ConnectionCard.ValidateName(d.Name);
            else new ConnectionCard(d.Name, d.Host, d.Port, d.User);
            if (SshSession.IsServer(d)) SshSession.Validate(d);
            if ((d.Region ?? "").Length > 50 || (d.Region ?? "").Any(Char.IsControl))
                throw new ArgumentException("请使用不超过 50 字的分组名称。");
        }
        void Store(List<Device> next) {
            Directory.CreateDirectory(directory);
            var dest = Path.Combine(directory, "devices.xml");
            var temp = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
            try {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    serializer.Serialize(stream, next);
                if (File.Exists(dest)) File.Replace(temp, dest, null); else File.Move(temp, dest);
                Items = next;
            } finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        public void Save(Device updated) {
            Validate(updated);
            var next = new List<Device>(Items);
            int index = next.FindIndex(d => d.Id == updated.Id);
            if (index < 0) next.Add(updated.Copy()); else next[index] = updated.Copy();
            Store(next);
        }
        public void SaveLogin(Device updated, SecureString password) {
            Validate(updated);
            if (updated.Protocol == QuickAssist.Protocol) {
                var assist = updated.Copy();
                assist.Host = ""; assist.User = ""; assist.PromptOnConnect = false;
                Save(assist);
                return;
            }
            var previous = Items.FirstOrDefault(x => x.Id == updated.Id);
            var entry = updated.Copy();
            if (password == null || password.Length == 0) {
                bool changed = previous != null && !SameLogin(previous, entry);
                bool conflict = Items.Any(x => x.Id != entry.Id && SharesVaultTarget(x, entry) && !SameLogin(x, entry));
                entry.PromptOnConnect = changed || (previous == null ? conflict : previous.PromptOnConnect);
                Save(entry);
                return;
            }
            if (!String.Equals(updated.Protocol,"RDP",StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("保存密码仅适用于 RDP 设备。");
            if (String.IsNullOrWhiteSpace(updated.User))
                throw new ArgumentException("保存密码时请同时填写远程电脑的登录账号。");
            if (password.Length > 1280)
                throw new ArgumentException("Windows 凭据最多支持 1280 个 UTF-16 字符。");
            // Until the vault confirms the write, a connection must ask for credentials.
            // Windows uses a single TERMSRV entry per host even across different ports.
            entry.PromptOnConnect = true;
            var next = new List<Device>(Items);
            for (int i = 0; i < next.Count; i++) {
                if (next[i].Id == entry.Id) next[i] = entry;
                else if (SharesVaultTarget(next[i], entry) && !SameLogin(next[i], entry)) {
                    next[i] = next[i].Copy();
                    next[i].PromptOnConnect = true;
                }
            }
            if (previous == null) next.Add(entry);
            Store(next);
            try { WindowsLogin.Store(updated.Host,updated.User,password); }
            catch (Win32Exception ex) {
                throw new InvalidOperationException("设备和账号已保存。Windows 未能保存密码，可在此窗口重试。\n" + ex.Message,ex);
            }
            var ready = entry.Copy();
            ready.PromptOnConnect = false;
            Save(ready);
        }
        static bool SharesVaultTarget(Device a, Device b) {
            return String.Equals(a.Protocol, "RDP", StringComparison.OrdinalIgnoreCase)
                && String.Equals(a.Host, b.Host, StringComparison.OrdinalIgnoreCase);
        }
        static bool SameLogin(Device a, Device b) {
            return String.Equals(a.Protocol,b.Protocol,StringComparison.OrdinalIgnoreCase)
                && String.Equals(a.Host, b.Host, StringComparison.OrdinalIgnoreCase)
                && a.Port == b.Port && String.Equals(a.User, b.User, StringComparison.OrdinalIgnoreCase);
        }
        public void RenameGroup(string previous,string name) {
            name=(name??"").Trim();
            if(name.Length==0 || name.Length>50 || name.Any(Char.IsControl))
                throw new ArgumentException("请输入 1 到 50 字的分组名称。");
            if(name=="全部设备" || name=="收藏设备" || name=="最近连接")
                throw new ArgumentException("该名称是系统保留名称，请换一个。");
            if(String.Equals(previous,name,StringComparison.Ordinal))return;
            if(Items.Any(d=>String.Equals(d.Region??"",name,StringComparison.Ordinal)))
                throw new ArgumentException("该分组名称已存在，请换一个，或逐个移动设备。");
            var next=Items.Select(d=>{
                if(!String.Equals(d.Region??"",previous,StringComparison.Ordinal))return d;
                var copy=d.Copy();copy.Region=name;return copy;
            }).ToList();
            Store(next);
        }
        public void Remove(Device d) { Store(Items.Where(x => x.Id != d.Id).ToList()); }
        public void Connect(Device d) {
            d = Items.FirstOrDefault(x => x.Id == d.Id) ?? d;
            Validate(d);
            ProcessStartInfo client;
            if (SshSession.IsServer(d)) client = SshSession.StartInfo(d);
            else if (String.Equals(d.Protocol,"RDP",StringComparison.OrdinalIgnoreCase)) client = RdpStartInfo(d);
            else throw new NotSupportedException("当前无法打开 " + d.Protocol + " 连接。");
            launch(client);
            MarkOpened(d);
        }
        internal void MarkOpened(Device d) {
            var current=Items.FirstOrDefault(x=>x.Id==d.Id);
            if(current==null) return;
            Device recent = current.Copy();
            recent.Last = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            Save(recent);
        }
        ProcessStartInfo RdpStartInfo(Device d) {
            Guid id;
            if (!Guid.TryParse(d.Id, out id)) throw new InvalidDataException("设备编号无效，请重新添加这台电脑。");
            string host = d.Host;
            IPAddress addr;
            if (IPAddress.TryParse(host, out addr) && addr.AddressFamily == AddressFamily.InterNetworkV6)
                host = "[" + addr + "]";
            string sessions = Path.Combine(directory, "connections");
            Directory.CreateDirectory(sessions);
            string body = "full address:s:" + host + ":" + d.Port.ToString(CultureInfo.InvariantCulture)
                + "\r\nusername:s:" + (d.User ?? "") + "\r\nauthentication level:i:2\r\nenablecredsspsupport:i:1\r\n";
            body += d.PromptOnConnect ? "prompt for credentials:i:1\r\n" : "prompt for credentials:i:0\r\n";
            // An already-starting client can still be opening its file when the user
            // changes the same device. Give each configuration its own immutable path.
            string fingerprint;
            using (var hash = SHA256.Create())
                fingerprint = BitConverter.ToString(hash.ComputeHash(Encoding.Unicode.GetBytes(body)), 0, 12).Replace("-", "");
            string path = Path.Combine(sessions, id.ToString("N") + "-" + fingerprint + ".rdp");
            string pending = Path.Combine(sessions, Guid.NewGuid().ToString("N") + ".tmp");
            try {
                File.WriteAllText(pending, body, Encoding.Unicode);
                if (File.Exists(path)) File.Replace(pending, path, null); else File.Move(pending, path);
            } finally { if (File.Exists(pending)) File.Delete(pending); }
            return new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "mstsc.exe"), "\"" + path + "\"") {
                UseShellExecute = false
            };
        }
    }
    internal static class WindowsLogin {
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        struct Credential {
            public uint Flags, Type;
            [MarshalAs(UnmanagedType.LPWStr)] public string TargetName;
            public IntPtr Comment;
            public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
            public uint CredentialBlobSize;
            public IntPtr CredentialBlob;
            public uint Persist, AttributeCount;
            public IntPtr Attributes, TargetAlias;
            [MarshalAs(UnmanagedType.LPWStr)] public string UserName;
        }
        [DllImport("advapi32.dll",EntryPoint="CredWriteW",ExactSpelling=true,CharSet=CharSet.Unicode,SetLastError=true)]
        [return:MarshalAs(UnmanagedType.Bool)]
        static extern bool Write(ref Credential credential,uint flags);

        [DllImport("advapi32.dll",EntryPoint="CredReadW",ExactSpelling=true,CharSet=CharSet.Unicode,SetLastError=true)]
        [return:MarshalAs(UnmanagedType.Bool)]
        static extern bool Read(string target,uint type,uint flags,out IntPtr credential);
        [DllImport("advapi32.dll",ExactSpelling=true)]
        static extern void CredFree(IntPtr credential);

        // Only recall a credential for the selected RDP host and exact saved account.
        // Never inspect unrelated vault entries, and never export the secret to a file.
        internal static string Recall(Device device) {
            if(device==null || device.PromptOnConnect || !String.Equals(device.Protocol,"RDP",StringComparison.OrdinalIgnoreCase)
                || String.IsNullOrWhiteSpace(device.Host) || String.IsNullOrWhiteSpace(device.User))return null;
            IntPtr ptr;
            if(!Read("TERMSRV/"+device.Host,1,0,out ptr))return null;
            try {
                var entry=(Credential)Marshal.PtrToStructure(ptr,typeof(Credential));
                if(!String.Equals(entry.UserName,device.User,StringComparison.OrdinalIgnoreCase)
                    || entry.CredentialBlob==IntPtr.Zero || entry.CredentialBlobSize==0
                    || entry.CredentialBlobSize>2560 || entry.CredentialBlobSize%2!=0)return null;
                return Marshal.PtrToStringUni(entry.CredentialBlob,(int)(entry.CredentialBlobSize/2));
            }finally{CredFree(ptr);}
        }

        public static void Store(string host,string user,SecureString password) {
            var entry=new Credential {Type=1, Persist=2, TargetName="TERMSRV/"+host,
                UserName=user, CredentialBlobSize=checked((uint)password.Length*2)};
            IntPtr secret=Marshal.SecureStringToGlobalAllocUnicode(password);
            try {
                entry.CredentialBlob=secret;
                if (!Write(ref entry,0)) throw new Win32Exception(Marshal.GetLastWin32Error());
            } finally { Marshal.ZeroFreeGlobalAllocUnicode(secret); }
        }
    }
}
