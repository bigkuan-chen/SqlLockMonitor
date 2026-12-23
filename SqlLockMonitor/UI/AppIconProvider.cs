using System.Reflection;

namespace SqlLockMonitor.UI;

internal static class AppIconProvider
{
    private const string ResourceName = "SqlLockMonitor.Assets.app.ico";

    public static Icon? Load()
    {
        try
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName);
            if (stream is not null)
            {
                return new Icon(stream);
            }
        }
        catch
        {
            // Ignore icon load failures and fall back to default form icon
        }

        return null;
    }
}
