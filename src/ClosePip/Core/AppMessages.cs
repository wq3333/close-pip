namespace ClosePip.Core;

internal static class AppMessages
{
    internal const int RefreshPip = 0x8000 + 1;
    internal const int CloseRequested = 0x8000 + 2;
    internal const int HotkeyCaptured = 0x8000 + 3;
    internal const int ShowSettings = 0x8000 + 4;
}

internal static class AppIdentity
{
    internal const string Name = "ClosePip";
    internal const string MutexName = @"Local\ClosePip.SingleInstance";
    internal const string ShowSettingsEventName = @"Local\ClosePip.ShowSettings";
}
