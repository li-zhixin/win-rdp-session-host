using System.Reflection;

namespace WinRdpSessionHost;

internal static class ProductInfo
{
    public const string Name = "Win RDP Session Host";
    public const string TaskName = "WinRdpSessionHost-AutoRepair";

    public static string Version
    {
        get
        {
            var informationalVersion = typeof(ProductInfo).Assembly
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
                .InformationalVersion;

            return string.IsNullOrWhiteSpace(informationalVersion)
                ? "0.0.1"
                : informationalVersion.Split('+')[0];
        }
    }
}
