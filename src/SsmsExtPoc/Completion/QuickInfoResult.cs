namespace SsmsExtPoc.Completion
{
    internal sealed class QuickInfoResult
    {
        public string Text;
        public string MsDescription;

        /// <summary>名稱起點，0-based。</summary>
        public int StartLine, StartColumn;
    }
}
