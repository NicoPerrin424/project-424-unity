#if UNITY_EDITOR
using System;
namespace Perrinn.Drive424
{
    // The runtime menu has no dependency on the Editor assembly or its transport.
    public static class Drive424EditorConnection
    {
        public static Action Toggle;
        public static string Label { get; set; } = "Connect to PERRINN";
        public static bool Failed { get; set; }
    }
}
#endif
