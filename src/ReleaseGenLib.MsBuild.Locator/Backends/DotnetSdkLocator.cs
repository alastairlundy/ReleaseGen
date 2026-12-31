namespace ReleaseGenLib.MsBuild.Locator.Backends;

internal class DotnetSdkLocator : MsBuildLocator
{
    private string dotnetExe;

    internal DotnetSdkLocator()
    {
        dotnetExe = OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet";
    }
    
    internal override VisualStudioInstance? GetInstance(bool allowAllRuntimeLocations)
    {
        
    }

    internal override IEnumerable<VisualStudioInstance?> GetInstances(bool allowAllRuntimeLocations)
    {
        
    }
}