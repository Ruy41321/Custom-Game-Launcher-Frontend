using System.Globalization;

namespace GameLauncher.Core.Android;

/// <summary>
/// Turns an API level into the version people know their phone by. A level newer than this table
/// is shown as itself, which is still true.
/// </summary>
public static class AndroidVersions
{
    public static string NameOf(int apiLevel) => apiLevel switch
    {
        <= 23 => "Android 6",
        24 or 25 => "Android 7",
        26 or 27 => "Android 8",
        28 => "Android 9",
        29 => "Android 10",
        30 => "Android 11",
        31 or 32 => "Android 12",
        33 => "Android 13",
        34 => "Android 14",
        35 => "Android 15",
        36 => "Android 16",
        _ => "API " + apiLevel.ToString(CultureInfo.InvariantCulture),
    };
}
