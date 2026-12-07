namespace PackCheck;

// The package cache the restore of this run filled: NUGET_PACKAGES, else the user's ~/.nuget/packages. The package a
// record is compared with is the one the build used, so it is looked up here (a self-test points the lookup elsewhere).
internal static class RestoreCache
{
    internal static string Folder()
    {
        var cache = Environment.GetEnvironmentVariable("NUGET_PACKAGES");
        if (!string.IsNullOrEmpty(cache)) return cache;
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(home, ".nuget", "packages");
    }
}
