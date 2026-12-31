namespace ReleaseGenLib.MsBuild.Locator;

[Flags]
public enum DiscoveryType
{
    /// <summary>
    /// 
    /// </summary>
    DeveloperConsole = 1,
    /// <summary>
    /// 
    /// </summary>
    VisualStudioSetup = 2,
    /// <summary>
    /// Discovery via the `dotnet --info` command.
    /// </summary>
    DotNetSdk = 4,
}