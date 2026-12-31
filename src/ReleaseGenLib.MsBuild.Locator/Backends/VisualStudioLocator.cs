namespace ReleaseGenLib.MsBuild.Locator.Backends;

internal class VisualStudioLocator : MsBuildLocator
{
    internal override VisualStudioInstance? GetInstance(bool allowAllRuntimeLocations)
    {
        throw new NotImplementedException();
    }

    internal override IEnumerable<VisualStudioInstance?> GetInstances(bool allowAllRuntimeLocations)
    {
        throw new NotImplementedException();
    }
}