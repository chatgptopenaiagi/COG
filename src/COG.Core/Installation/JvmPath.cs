namespace Cog;

internal static class JvmPath
{
    // Vendor launchers can expand paths into cmd.exe syntax internally.
    // Always retain the real path. On some JVMs, a short alias can pass
    // "java -version" but fail to locate the compiler or boot class path.
    public static bool UnsafeForBatch(string path)=>path.IndexOfAny(['&','|','^','!','%','<','>','\r','\n','"'])>=0;
    public const string LocationHelp="In Manage installation locations, choose a short folder with basic Latin letters and no shell punctuation. Install the JDK and build tool there. Existing versions stay in place.";
    public static string Home(string verifiedJava)=>Path.GetDirectoryName(Path.GetDirectoryName(verifiedJava)!)!;
    public static void Isolate(System.Diagnostics.ProcessStartInfo info)
    {
        foreach(string key in new[]{"_JAVA_OPTIONS","JAVA_TOOL_OPTIONS","JDK_JAVA_OPTIONS","JDK_JAVAC_OPTIONS",
            "JAVA_OPTS","GRADLE_OPTS","CLASSPATH","KOTLIN_OPTS","_KOTLIN_COMPILER","_KOTLIN_TOOL","_KOTLIN_RUNNER"})info.Environment.Remove(key);
    }
}
