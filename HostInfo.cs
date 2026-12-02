using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace GlobalDesk {
    internal sealed class HostAddress {
        public string Host, Label;
        public bool PrivateNetwork, Gateway;
        public override string ToString() { return Label; }
    }

    internal sealed class HostInfo {
        public string Name, User, Status;
        public int Port;
        public List<HostAddress> Addresses;
        public HostAddress LocalAddress {
            get { return Addresses.First(x => !x.PrivateNetwork); }
        }
        public ConnectionCard LocalCard() { return new ConnectionCard(Name, LocalAddress.Host, Port, User); }

        static object Setting(string path, string key) {
            try {
                using (var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,
                    Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Registry32))
                using (var node = root.OpenSubKey(path))
                    return node == null ? null : node.GetValue(key);
            } catch (UnauthorizedAccessException) { return null; }
            catch (SecurityException) { return null; }
            catch (IOException) { return null; }
        }
        public static HostInfo Read() {
            const string terminal = @"SYSTEM\CurrentControlSet\Control\Terminal Server";
            string edition = Setting(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion","EditionID") as string ?? "";
            object deny = Setting(@"SOFTWARE\Policies\Microsoft\Windows NT\Terminal Services","fDenyTSConnections")
                ?? Setting(terminal,"fDenyTSConnections");
            object portValue = Setting(terminal+@"\WinStations\RDP-Tcp","PortNumber");
            int port = portValue is int ? (int)portValue : 3389;
            string status;
            if (edition.StartsWith("Core",StringComparison.OrdinalIgnoreCase))
                status = "Windows 家庭版不支持作为系统远程桌面被控端。";
            else if (!(deny is int)) status = "请在系统设置中确认远程桌面开关。";
            else status = (int)deny == 0 ? "远程桌面开关已启用" : "远程桌面未启用，请到系统设置中开启。";
            if (!(portValue is int) || port < 1 || port > 65535) {
                status += " 端口暂按默认值 3389 填写。"; port = 3389;
            }
            string machine = Environment.MachineName;
            var addresses = new List<HostAddress>();
            try {
                foreach (var nic in NetworkInterface.GetAllNetworkInterfaces()) {
                    if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    try {
                        var network = nic.GetIPProperties();
                        string description = (nic.Name + " " + nic.Description).ToLowerInvariant();
                        bool vpn = nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel || nic.NetworkInterfaceType == NetworkInterfaceType.Ppp
                            || new[]{"tailscale","zerotier","wireguard","wintun","openvpn","tap-windows"," vpn"}.Any(description.Contains);
                        bool gateway = network.GatewayAddresses.Any(g=>!g.Address.Equals(IPAddress.Any) && !g.Address.Equals(IPAddress.IPv6Any));
                        foreach (var entry in network.UnicastAddresses) {
                            var ip = entry.Address;
                            if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any)) continue;
                            if (ip.AddressFamily == AddressFamily.InterNetwork) {
                                byte[] bytes = ip.GetAddressBytes();
                                if (bytes[0] == 169 && bytes[1] == 254) continue;
                            } else if (ip.AddressFamily != AddressFamily.InterNetworkV6 || ip.IsIPv6LinkLocal || ip.IsIPv6Multicast) continue;
                            addresses.Add(new HostAddress {Host=ip.ToString(),Label=nic.Name+"  ·  "+ip, PrivateNetwork=vpn, Gateway=gateway});
                        }
                    } catch (NetworkInformationException) { continue; }
                }
            } catch (NetworkInformationException) { /* The computer name remains available offline. */ }
            addresses = addresses.OrderByDescending(a=>a.Gateway).ThenBy(a=>a.Host.Contains(":"))
                .ThenBy(a=>a.Label,StringComparer.OrdinalIgnoreCase).ToList();
            addresses.Add(new HostAddress {Host=machine,Label="电脑名称  ·  "+machine});
            return new HostInfo {Name=machine, User=Environment.UserDomainName+"\\"+Environment.UserName,
                Status=status,Port=port,Addresses=addresses};
        }
    }

    internal sealed class ConnectionInfoWindow {
        readonly Window window;
        HostInfo info;
        T Find<T>(string id) where T:FrameworkElement { return (T)window.FindName(id); }
        public ConnectionInfoWindow(Window owner, HostInfo initial) {
            using (var s=typeof(HostInfo).Assembly.GetManifestResourceStream("ConnectionInfo.xaml"))
                window=(Window)XamlReader.Load(s);
            if (owner != null) { window.Owner=owner; window.WindowStartupLocation=WindowStartupLocation.CenterOwner; window.Icon=owner.Icon; }
            else {
                using(var s=typeof(HostInfo).Assembly.GetManifestResourceStream("GlobalDesk.ico"))
                    window.Icon=new IconBitmapDecoder(s,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad).Frames.OrderByDescending(i=>i.PixelWidth).First();
            }
            window.MaxHeight=Math.Max(320,SystemParameters.WorkArea.Height-28);
            info=initial;
            Find<TextBlock>("Machine").Text=info.Name;
            Find<TextBox>("Account").Text=info.User;
            Find<TextBox>("Port").Text=info.Port.ToString(CultureInfo.InvariantCulture);
            Find<RadioButton>("Lan").Checked+=delegate { FillAddresses(null); };
            Find<RadioButton>("Away").Checked+=delegate { FillAddresses(null); };
            Find<ComboBox>("Addresses").SelectionChanged+=delegate {
                var choice=Find<ComboBox>("Addresses").SelectedItem as HostAddress;
                Find<TextBox>("ManualAddress").Visibility=choice!=null && choice.Host==null ? Visibility.Visible : Visibility.Collapsed;
                Find<TextBlock>("Feedback").Text="";
            };
            Find<Button>("Refresh").Click+=delegate {
                var chosen=Find<ComboBox>("Addresses").SelectedItem as HostAddress;
                var port=Find<TextBox>("Port");
                string previous=info.Port.ToString(CultureInfo.InvariantCulture);
                info=HostInfo.Read();
                if(port.Text==previous) port.Text=info.Port.ToString(CultureInfo.InvariantCulture);
                FillAddresses(chosen);
            };
            Find<Button>("OpenSettings").Click+=delegate {
                try { Process.Start(new ProcessStartInfo("ms-settings:remotedesktop"){UseShellExecute=true}); }
                catch(Win32Exception) {
                    try { Process.Start(Path.Combine(Environment.SystemDirectory,"SystemPropertiesRemote.exe")); }
                    catch(Win32Exception) { Find<TextBlock>("Feedback").Text="请打开 Windows 设置 → 系统 → 远程桌面。"; }
                }
            };
            Find<Button>("ReceiveAssist").Click+=delegate {QuickAssist.Open(window,false);};
            Find<Button>("CopyCard").Click+=delegate {
                try {
                    var choice=Find<ComboBox>("Addresses").SelectedItem as HostAddress;
                    string host=choice==null || choice.Host==null ? Find<TextBox>("ManualAddress").Text.Trim() : choice.Host;
                    int port;
                    if(!Int32.TryParse(Find<TextBox>("Port").Text,out port)) throw new ArgumentException("请填写数字端口。");
                    var card=new ConnectionCard(info.Name,host,port,Find<TextBox>("Account").Text.Trim());
                    Clipboard.SetText(card.ToString());
                    Find<TextBlock>("Feedback").Text="已复制。到连接方的 GlobalDesk 新建设备，点击「粘贴连接信息」。";
                } catch(ArgumentException ex) {Find<TextBlock>("Feedback").Text=ex.Message;}
                catch(System.Runtime.InteropServices.ExternalException) {Find<TextBlock>("Feedback").Text="剪贴板暂时被占用，请再点一次复制。";}
            };
            FillAddresses(null);
        }
        void FillAddresses(HostAddress previous) {
            bool away=Find<RadioButton>("Away").IsChecked==true;
            Find<TextBlock>("RdpState").Text=info.Status;
            Find<TextBlock>("ScopeHint").Text=away
                ? "两端先接入同一专用网络，再选组网地址。已有可达的云服务器域名或地址，也可手动填写。"
                : "两台电脑连接同一个局域网时，选择这台电脑正在使用的 Wi-Fi 或网线地址。";
            var choices=info.Addresses.Where(a=>a.PrivateNetwork==away).ToList();
            choices.Add(new HostAddress {Label="手动填写可达的 IP 或域名"});
            var combo=Find<ComboBox>("Addresses");combo.ItemsSource=choices;
            combo.SelectedItem=previous==null ? choices[0] : choices.FirstOrDefault(a=>a.Host==previous.Host)??choices[0];
            Find<TextBlock>("Feedback").Text="";
        }
        public Window Window { get {return window;} }
    }

    public static class InfoProgram {
        [STAThread] public static void Main() {
            try {
                var app=new Application();
                app.Run(new ConnectionInfoWindow(null,HostInfo.Read()).Window);
            } catch(Exception ex) { MessageBox.Show(ex.Message,"本机连接信息"); }
        }
    }
}
