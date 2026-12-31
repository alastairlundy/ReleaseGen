namespace ReleaseGenLib.MsBuild.Locator;

public class VisualStudioInstance : IEquatable<VisualStudioInstance>
{
    
    /// <summary>
    /// 
    /// </summary>
    public string Name { get; internal init; }
    
    /// <summary>
    /// 
    /// </summary>
    public Version Version { get;  internal init;}
    
    /// <summary>
    /// 
    /// </summary>
    public DiscoveryType DiscoveryType { get;  internal init;}
    
    /// <summary>
    /// 
    /// </summary>
    public string VisualStudioRootPath { get;  internal init;}
    
    /// <summary>
    /// 
    /// </summary>
    public string MSBuildPath { get;  internal init;}

    public bool Equals(VisualStudioInstance? other)
    {
        if (other is null) return false;
        
        if (ReferenceEquals(this, other)) return true;
        
        return Name == other.Name && Version.Equals(other.Version)
                                  && DiscoveryType == other.DiscoveryType
                                  && VisualStudioRootPath == other.VisualStudioRootPath
                                  && MSBuildPath == other.MSBuildPath;
    }

    public override bool Equals(object? obj)
    {
        if (obj is null) return false;
        
        if(obj is  VisualStudioInstance other) 
            return Equals(other);

        return Equals((VisualStudioInstance)obj);
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(Name, Version, (int)DiscoveryType, VisualStudioRootPath, MSBuildPath);
    }

    public static bool operator ==(VisualStudioInstance? left, VisualStudioInstance? right) => Equals(left, right);

    public static bool operator !=(VisualStudioInstance? left, VisualStudioInstance? right) => !Equals(left, right);

    internal static bool Equals(VisualStudioInstance? left, VisualStudioInstance? right)
    {
        if(left is null && right is null) 
            return true;
        
        if (left is null || right is null)
            return false;
        
        return left.Equals(right);
    }
}