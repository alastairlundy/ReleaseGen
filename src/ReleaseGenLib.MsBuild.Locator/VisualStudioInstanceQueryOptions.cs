namespace ReleaseGenLib.MsBuild.Locator;

public class VisualStudioInstanceQueryOptions : IEquatable<VisualStudioInstanceQueryOptions>
{
#if NET10_0_OR_GREATER
    public VisualStudioInstanceQueryOptions() : this(Default.AllowAllDotnetLocations, Default.AllowAllRuntimeLocations,
        Default.DiscoveryTypes, Default.WorkingDirectory)
    {
    }

    internal VisualStudioInstanceQueryOptions(bool allowAllDotnetLocations, bool allowAllRuntimeLocations,
        DiscoveryType discoveryTypes, string workingDirectory)
    {
        AllowAllDotnetLocations = allowAllDotnetLocations;
        AllowAllRuntimeLocations = allowAllRuntimeLocations;
        DiscoveryTypes = discoveryTypes;
        WorkingDirectory = workingDirectory;
    }
#else
    public VisualStudioInstanceQueryOptions() : this(Default.DiscoveryTypes, Default.WorkingDirectory)
    {
    }

    internal VisualStudioInstanceQueryOptions(DiscoveryType discoveryTypes, string workingDirectory)
    {
        DiscoveryTypes = discoveryTypes;
        WorkingDirectory = workingDirectory;
    }
#endif
    
#if NET10_0_OR_GREATER
    /// <summary>
    /// 
    /// </summary>
    public bool AllowAllDotnetLocations { get; set; }

    /// <summary>
    /// 
    /// </summary>
    public bool AllowAllRuntimeLocations { get; set; }
#endif
    /// <summary>
    /// 
    /// </summary>
    public DiscoveryType DiscoveryTypes { get; set; }

    /// <summary>
    /// 
    /// </summary>
    public string WorkingDirectory { get; set; }

    /// <summary>
    /// 
    /// </summary>
    public static VisualStudioInstanceQueryOptions Default
    {
        get
        {
#if NET10_0_OR_GREATER
            const DiscoveryType discoveryType = DiscoveryType.DotNetSdk;
            
            return new VisualStudioInstanceQueryOptions(false, false,
                discoveryType, Environment.CurrentDirectory);
#else
            const DiscoveryType discoveryType = DiscoveryType.VisualStudio | DiscoveryType.DeveloperConsole;
            
            return new VisualStudioInstanceQueryOptions(discoveryType, Environment.CurrentDirectory);
#endif
        }
    }

    public bool Equals(VisualStudioInstanceQueryOptions? other)
    {
        if (other is null) return false;
        
#if NET10_0_OR_GREATER        
        return AllowAllDotnetLocations == other.AllowAllDotnetLocations 
               && AllowAllRuntimeLocations == other.AllowAllRuntimeLocations 
               && DiscoveryTypes == other.DiscoveryTypes && WorkingDirectory == other.WorkingDirectory;
#else
        return DiscoveryTypes == other.DiscoveryTypes && WorkingDirectory == other.WorkingDirectory;
#endif
    }

    public override bool Equals(object? obj)
    {
        if (obj is null) return false;

        if(obj is VisualStudioInstanceQueryOptions other) 
            return Equals(other);
        
        return Equals((VisualStudioInstanceQueryOptions)obj);
    }

    public override int GetHashCode()
    {
#if NET10_0_OR_GREATER
        return HashCode.Combine(AllowAllDotnetLocations, AllowAllRuntimeLocations, (int)DiscoveryTypes, WorkingDirectory);
#else
        return HashCode.Combine((int)DiscoveryTypes, WorkingDirectory);
#endif
    }

    public static bool operator ==(VisualStudioInstanceQueryOptions? left, VisualStudioInstanceQueryOptions? right)
    {
        return Equals(left, right);
    }

    public static bool operator !=(VisualStudioInstanceQueryOptions? left, VisualStudioInstanceQueryOptions? right)
    {
        return !Equals(left, right);
    }
}