using System.Reflection;

[assembly: AssemblyTitle("OffLineAI")]
[assembly: AssemblyProduct("OffLineAI")]
[assembly: AssemblyDescription("开源免费离线 AI 启动器")]
[assembly: AssemblyCompany("OffLineAI")]
[assembly: AssemblyVersion("1.1.3.0")]
[assembly: AssemblyFileVersion("1.1.3.0")]

namespace PocketAI
{
    public static class AppInfo
    {
        public const string Version = "1.1.3";

#if USB_EDITION
        public const string Edition = "usb";
        public const string EditionName = "U盘便携版";
        public const string UpdateAsset = "OffLineAI-USB-Setup.exe";
#else
        public const string Edition = "pc";
        public const string EditionName = "电脑版";
        public const string UpdateAsset = "OffLineAI-PC-Setup.exe";
#endif

        public const string Repo = "yunqin350/OffLineAI";
        public const string RepoUrl = "https://github.com/yunqin350/OffLineAI";
        public const string ReleaseApiUrl = "https://api.github.com/repos/yunqin350/OffLineAI/releases/latest";
    }
}
