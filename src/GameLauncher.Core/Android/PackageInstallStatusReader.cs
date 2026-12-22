namespace GameLauncher.Core.Android;

/// <summary>
/// What Android's installer answered, as a reason a person can be told. The numbers are the
/// platform's <c>PackageInstaller.STATUS_*</c>; the text beside them carries what they leave out.
/// </summary>
public static class PackageInstallStatusReader
{
    public const int Success = 0;
    public const int Aborted = 3;

    private const int Blocked = 2;
    private const int Conflict = 5;
    private const int Incompatible = 7;

    /// <summary>Null when the user declined, which is an answer rather than a failure.</summary>
    public static PackageInstallFailure? ReasonOf(int status, string? message)
    {
        if (status == Aborted)
        {
            return null;
        }

        bool Says(string code) => message?.Contains(code, StringComparison.Ordinal) ?? false;

        if (Says("VERSION_DOWNGRADE"))
        {
            return PackageInstallFailure.Downgrade;
        }

        if (Says("OLDER_SDK"))
        {
            return PackageInstallFailure.DeviceTooOld;
        }

        return status switch
        {
            Blocked => PackageInstallFailure.Blocked,
            Conflict => PackageInstallFailure.SignatureConflict,
            Incompatible => PackageInstallFailure.Incompatible,
            _ => PackageInstallFailure.Failed,
        };
    }
}
