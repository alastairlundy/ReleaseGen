using ReleaseGenLib.MsBuild.Locator.Backends;

namespace ReleaseGenLib.MsBuild.Locator;

public static class MSBuildLocator
{
    private static List<VisualStudioInstance> registeredInstances = [];

    private static List<string> msBuildPaths = [];

    private static DotnetSdkLocator _dotnetSdkLocator = new();
    private static VisualStudioLocator _visualStudioLocator = new();
    
    /// <summary>
    /// 
    /// </summary>
    /// <returns></returns>
    public static VisualStudioInstance RegisterDefaults()
    {
        VisualStudioInstance instance = QueryVisualStudioInstances().First();

        RegisterInstance(instance);
        
        return instance;
    }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="instance"></param>
    public static void RegisterInstance(VisualStudioInstance instance)
    {
        ArgumentNullException.ThrowIfNull(instance);

        if (CanRegister)
        {
            RegisterMSBuildPath(instance.MSBuildPath);
            
            registeredInstances.Add(instance);
        }
    }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="msBuildPath"></param>
    /// <exception cref="ArgumentException"></exception>
    public static void RegisterMSBuildPath(string msBuildPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(msBuildPath);

        RegisterMSBuildPath([msBuildPath]);
    }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="msBuildSearchPaths"></param>
    /// <exception cref="ArgumentNullException"></exception>
    /// <exception cref="ArgumentException"></exception>
    public static void RegisterMSBuildPath(string[] msBuildSearchPaths)
    {
        ArgumentNullException.ThrowIfNull(msBuildSearchPaths);
        
        if (msBuildSearchPaths.Length == 0)
            throw new ArgumentException("");
        
        if (msBuildSearchPaths.Length == 1)
            ArgumentException.ThrowIfNullOrEmpty(msBuildSearchPaths[0]);


        msBuildPaths.AddRange(msBuildSearchPaths);
        
        
    }

    /// <summary>
    /// 
    /// </summary>
    /// <returns></returns>
    public static IEnumerable<VisualStudioInstance> QueryVisualStudioInstances() 
        => QueryVisualStudioInstances(VisualStudioInstanceQueryOptions.Default);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="options"></param>
    /// <returns></returns>
    public static IEnumerable<VisualStudioInstance> QueryVisualStudioInstances(VisualStudioInstanceQueryOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        
        string[] searchPaths = [.. msBuildPaths];
        
        bool allowAllDotnetLocations = options.AllowAllDotnetLocations || AllowQueryAllDotnetLocations;
        bool allowAllRuntimeLocations = options.AllowAllRuntimeLocations || AllowQueryAllRuntimeVersions;

        IEnumerable<VisualStudioInstance> instances;

      //  return instances.Where(x => x.DiscoveryType.HasFlag(options.DiscoveryTypes));
    }
    
    /// <summary>
    /// 
    /// </summary>
    public static void Unregister()
    {
        msBuildPaths.Clear();
        registeredInstances.Clear();
        
        
    }

    public static bool CanRegister
    {
        get
        {
            return registeredInstances.Any(x => x.)
        }
    }

    public static bool IsRegistered => msBuildPaths.Count > 0;
    
    /// <summary>
    /// 
    /// </summary>
    public static bool AllowQueryAllRuntimeVersions { get; set; }
    
    /// <summary>
    /// 
    /// </summary>
    public static bool AllowQueryAllDotnetLocations { get; set; }
}