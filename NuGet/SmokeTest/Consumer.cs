using VCE_VirtualizedMagazine;

public static class MagazineInfo
{
    public static int RoundsRemaining(VirtualizedMagazine magazine) => magazine.LoadedCount;

#if Client
    public const string EventReader = nameof(VirtualizedMagazine.ClientEventRead);
#elif Server
    public const string EventReader = nameof(VirtualizedMagazine.ServerEventRead);
#else
#error Select a Client or Server build.
#endif
}
