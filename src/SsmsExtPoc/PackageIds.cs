using System;

namespace SsmsExtPoc
{
    internal static class PackageGuids
    {
        public const string PackageString = "98f8cc5f-e3b6-47de-b3f7-cfa0031971ba";
        public const string CmdSetString = "4b6ec31c-edb6-417c-a9f3-7d47dcd72864";

        public static readonly Guid CmdSet = new Guid(CmdSetString);
    }

    internal static class PackageIds
    {
        public const int ShowConnection = 0x0100;
        public const int FormatSql = 0x0101;
        public const int CompletionSpike = 0x0102;
        public const int ToggleCompletion = 0x0103;
        public const int RefreshCompletion = 0x0104;
        public const int ToggleAutoAlias = 0x0105;
    }
}
