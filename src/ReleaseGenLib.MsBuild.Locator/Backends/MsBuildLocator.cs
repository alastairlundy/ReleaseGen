namespace ReleaseGenLib.MsBuild.Locator.Backends;

internal abstract class MsBuildLocator
{
    internal abstract VisualStudioInstance? GetInstance(bool allowAllRuntimeLocations);
    
    internal abstract IEnumerable<VisualStudioInstance?> GetInstances(bool allowAllRuntimeLocations);
}