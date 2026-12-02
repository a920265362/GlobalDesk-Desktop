using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Renci.SshNet;
using Renci.SshNet.Common;

namespace GlobalDesk {
    internal sealed class WorkspaceLogin : IDisposable {
        readonly string root;
        readonly Device device;
        readonly Func<string,bool> verify;
        readonly string user;
        string secret;
        readonly List<IDisposable> keys=new List<IDisposable>();
        public WorkspaceLogin(string root,Device device,string user,string secret,Func<string,bool> verify) {
            this.root=root;this.device=device.Copy();this.user=user;this.secret=secret;this.verify=verify;
        }
        static string Digest(string s) {
            using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(s))).Replace("-","");
        }
        static string Endpoint(Device d) { return SshSession.Address(d.Host).ToLowerInvariant()+"\n"+d.Port; }
        static string CachePath(string root,Device d,string user) {
            return Path.Combine(root,"ssh-logins",Digest(d.Id+"\n"+Endpoint(d)+"\n"+user+"\n"+d.IdentityFile));
        }
        internal static string Recall(string root,Device d,string user) {
            string path=CachePath(root,d,user);
            if(!File.Exists(path))return null;
            byte[] bytes=null;
            try {bytes=ProtectedData.Unprotect(File.ReadAllBytes(path),null,DataProtectionScope.CurrentUser);return Encoding.UTF8.GetString(bytes);}
            catch(CryptographicException){return null;}
            finally{if(bytes!=null)Array.Clear(bytes,0,bytes.Length);}
        }
        internal static void Remember(string root,Device d,string user,string value) {
            string path=CachePath(root,d,user);
            if(value==null){if(File.Exists(path))File.Delete(path);return;}
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var bytes=Encoding.UTF8.GetBytes(value);string tmp=path+"."+Guid.NewGuid().ToString("N");
            try {
                File.WriteAllBytes(tmp,ProtectedData.Protect(bytes,null,DataProtectionScope.CurrentUser));
                if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);
            } finally {Array.Clear(bytes,0,bytes.Length);if(File.Exists(tmp))File.Delete(tmp);}
        }
        ConnectionInfo Config() {
            AuthenticationMethod auth;
            if(String.IsNullOrEmpty(device.IdentityFile)) auth=new PasswordAuthenticationMethod(user,secret??"");
            else {
                var key=String.IsNullOrEmpty(secret)?new PrivateKeyFile(device.IdentityFile):new PrivateKeyFile(device.IdentityFile,secret);
                lock(keys)keys.Add(key);
                auth=new PrivateKeyAuthenticationMethod(user,key);
            }
            return new ConnectionInfo(SshSession.Address(device.Host),device.Port,user,auth){Timeout=TimeSpan.FromSeconds(15)};
        }
        void CheckHost(object sender,HostKeyEventArgs e) {
            e.CanTrust=false;
            string fingerprint="SHA256:"+e.FingerPrintSHA256;
            Directory.CreateDirectory(Path.Combine(root,"ssh-hosts"));
            string path=Path.Combine(root,"ssh-hosts",Digest(Endpoint(device)));
            if(!File.Exists(path)) {
                if(!verify(device.Host+":"+device.Port+"\n"+e.HostKeyName+"  "+fingerprint))return;
                string temp=path+"."+Guid.NewGuid().ToString("N");
                try {File.WriteAllText(temp,fingerprint);try {File.Move(temp,path);}catch(IOException){if(!File.Exists(path))throw;}}
                finally {if(File.Exists(temp))File.Delete(temp);}
            }
            if(File.ReadAllText(path)!=fingerprint)throw new SshException("服务器主机指纹与上次不同，连接已停止。请先与服务器管理员核对。");
            e.CanTrust=true;
        }
        public SshClient OpenShell() {
            var client=new SshClient(Config()){KeepAliveInterval=TimeSpan.FromSeconds(30)};
            client.HostKeyReceived+=CheckHost;
            try {client.Connect();return client;} catch {client.Dispose();throw;}
        }
        public SftpClient OpenFiles() {
            var client=new SftpClient(Config()){OperationTimeout=TimeSpan.FromSeconds(25)};
            client.HostKeyReceived+=CheckHost;
            try {client.Connect();return client;} catch {client.Dispose();throw;}
        }
        public void Dispose(){secret=null;lock(keys){foreach(var key in keys)key.Dispose();keys.Clear();}}
    }

    internal static class WorkspaceTransfers {
        public static string RemoteName(string dir,string leaf) {
            if(String.IsNullOrEmpty(leaf)||leaf=="."||leaf==".."||leaf.Contains("/")||leaf.IndexOf('\0')>=0)
                throw new IOException("远程文件名无效。");
            return dir.TrimEnd('/')+"/"+leaf;
        }
        public static void Upload(SftpClient c,string dir,string local,CancellationToken cancel) {
            string target=RemoteName(dir,Path.GetFileName(local));
            if(c.Exists(target))throw new IOException("此目录已有同名文件，请更换文件名后上传。");
            string temp=RemoteName(dir,".globaldesk-"+Guid.NewGuid().ToString("N")+".part");
            bool owned=false;
            try {
                using(var input=File.OpenRead(local))
                using(var output=c.Open(temp,FileMode.CreateNew,FileAccess.Write)){owned=true;Copy(input,output,cancel);}
                cancel.ThrowIfCancellationRequested();c.RenameFile(temp,target);owned=false;
            }finally{if(owned && c.IsConnected)try{c.DeleteFile(temp);}catch(Exception){}}
        }
        public static void Download(SftpClient c,string remote,string local,CancellationToken cancel) {
            string temp=Path.Combine(Path.GetDirectoryName(local),".globaldesk-"+Guid.NewGuid().ToString("N")+".part");
            try {
                using(var input=c.OpenRead(remote))
                using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))Copy(input,output,cancel);
                cancel.ThrowIfCancellationRequested();if(File.Exists(local))File.Replace(temp,local,null);else File.Move(temp,local);
            }finally{if(File.Exists(temp))File.Delete(temp);}
        }
        static void Copy(Stream input,Stream output,CancellationToken cancel) {
            var buf=new byte[65536];int n;
            while((n=input.Read(buf,0,buf.Length))>0){cancel.ThrowIfCancellationRequested();output.Write(buf,0,n);}
        }
    }
}
