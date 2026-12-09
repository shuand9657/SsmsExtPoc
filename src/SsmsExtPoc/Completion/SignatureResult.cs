using System.Collections.Generic;

namespace SsmsExtPoc.Completion
{
    internal sealed class ParameterInfo
    {
        public string Display;
        public string Description;
    }

    internal sealed class SignatureInfo
    {
        public string Name;
        public string Returns;
        public string Description;
        public bool Parentheses;
        public bool VarArg;
        public readonly List<ParameterInfo> Parameters = new List<ParameterInfo>();

        /// <summary>目前參數；可變參數函數超出範圍時停在最後一個。</summary>
        public int Highlight(int index)
        {
            if (Parameters.Count == 0)
                return -1;
            if (index < Parameters.Count)
                return index;
            return VarArg ? Parameters.Count - 1 : -1;
        }
    }

    internal sealed class SignatureResult
    {
        public readonly List<SignatureInfo> Signatures = new List<SignatureInfo>();
        public int ParameterIndex;

        /// <summary>函數名稱（EXEC 時為 EXEC 關鍵字）的起點，0-based。</summary>
        public int NameLine, NameColumn;
    }
}
