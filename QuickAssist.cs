using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace GlobalDesk {
    internal static class QuickAssist {
        public const string Protocol="QuickAssist";
        public static bool Open(Window owner,bool helping) {
            var w=new Window {Owner=owner, Title=helping?"发起无密码协助":"接收无密码协助", Width=440,
                SizeToContent=SizeToContent.Height, WindowStartupLocation=WindowStartupLocation.CenterOwner,
                ResizeMode=ResizeMode.NoResize, FontFamily=owner.FontFamily, FontSize=14,
                Background=owner.Background, Foreground=owner.Foreground, Icon=owner.Icon};
            w.Resources.MergedDictionaries.Add(owner.Resources);
            var panel=new StackPanel {Margin=new Thickness(22)};
            panel.Children.Add(new TextBlock {Text=helping?"帮助另一台电脑":"让对方协助这台电脑",FontSize=21,FontWeight=FontWeights.SemiBold});
            string instructions=helping
                ? "1. 双方联网，打开快速助手。你选择「帮助他人」，按提示登录自己的微软账号。\n\n2. 把 6 位协助码告诉对方。对方输入并允许后，你就能看到屏幕。\n\n3. 需要操作时，点「请求控制」，由对方再点一次允许。"
                : "1. 双方联网，向帮助你的人索取 6 位协助码。\n\n2. 在快速助手中输入协助码，核对帮助者后点「允许」。\n\n3. 对方请求控制时由你确认，结束时可随时断开。";
            panel.Children.Add(new TextBlock {Name="AssistInstructions", Text=instructions, TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,12,0,12)});
            var help=new TextBlock {Text="也可按 Ctrl + Windows + Q 打开。尚未安装时，可在 Microsoft Store 搜索「快速助手」。",
                TextWrapping=TextWrapping.Wrap,Foreground=Brushes.LightGray,Margin=new Thickness(0,2,0,12)};
            panel.Children.Add(help);
            var go=new Button {Name="OpenQuickAssist",Content="打开 Windows 快速助手",Height=40};
            go.Click+=delegate {
                try {
                    string exe=Path.Combine(Environment.SystemDirectory,"quickassist.exe");
                    Process.Start(new ProcessStartInfo(File.Exists(exe)?exe:"ms-quick-assist://"){UseShellExecute=true});
                    w.DialogResult=true;
                } catch(Win32Exception) {help.Text="未能打开。请在 Windows 开始菜单搜索「快速助手」；若未安装，在 Microsoft Store 搜索并安装。";}
            };
            panel.Children.Add(go);w.Content=panel;
            return w.ShowDialog()==true;
        }
    }
}
