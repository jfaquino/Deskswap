namespace Deskswap.Platform;

/// <summary>Lets one instance run at a time.</summary>
public static class SingleInstance
{
    /// <summary>Takes the place of the running instance, if there is none.</summary>
    /// <param name="name">The mutex's name.</param>
    /// <returns>The mutex, to keep until the app exits, or <see langword="null"/> if another instance runs.</returns>
    public static Mutex? TryTake(string name)
    {
        try
        {
            var mutex = new Mutex(initiallyOwned: true, name, out bool isFirst);
            if (isFirst)
            {
                return mutex;
            }

            mutex.Dispose();
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null; // The other instance runs as administrator, so this one may not even open its mutex.
        }
    }
}
