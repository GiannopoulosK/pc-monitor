namespace PcMonitor.App; static class Xmas { public static bool IsOn(bool? choice, DateTime now) => choice ?? now.Month == 12; }
