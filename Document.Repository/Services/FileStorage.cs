namespace Document.Repository.Services;

/// <summary>
/// Where uploaded files live. Defaults to wwwroot; set Storage:RootPath to keep uploads
/// outside the application folder so that a redeploy cannot remove them.
/// </summary>
public class FileStorage
{
    public string RootPath { get; }

    public FileStorage(IConfiguration configuration, IWebHostEnvironment environment)
    {
        var configured = configuration["Storage:RootPath"];
        RootPath = string.IsNullOrWhiteSpace(configured)
            ? Path.GetFullPath(environment.WebRootPath)
            : Path.GetFullPath(configured, environment.ContentRootPath);
    }

    /// <summary>
    /// Resolves a stored relative path, rejecting anything that escapes the storage root.
    /// </summary>
    public string Resolve(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath))
        {
            throw new ArgumentException("Invalid file path.");
        }

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(Path.Combine(RootPath, relativePath));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new ArgumentException("Invalid file path.", ex);
        }

        var root = Path.TrimEndingDirectorySeparator(RootPath) + Path.DirectorySeparatorChar;
        if (!fullPath.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Invalid file path.");
        }

        return fullPath;
    }
}
