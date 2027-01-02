namespace System.Runtime.CompilerServices
{
    /// <summary>C# 9 init-only setters need this type, which Unity's .NET Standard 2.1 profile lacks.</summary>
    internal static class IsExternalInit
    {
    }
}
