#if UNITY_EDITOR
using System.IO;
using System.Text;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Build.Player;

public class Drive424EditorOnlyPlayerTests
{
    [Test]
    public void PlayerAssemblyOmitsTheEditorConnectionAndItsMenuAction()
    {
        string output = Path.Combine(Path.GetTempPath(), "drive424-editor-footer-player-scripts");
        Directory.CreateDirectory(output);
        var result = PlayerBuildInterface.CompilePlayerScripts(new ScriptCompilationSettings {
            target = BuildTarget.StandaloneOSX, group = BuildTargetGroup.Standalone,
            options = ScriptCompilationOptions.None
        }, output);
        Assert.That(result.assemblies, Is.Not.Empty, "Player scripts must compile successfully");
        string path = Path.Combine(output, "Assembly-CSharp.dll");
        Assert.That(File.Exists(path), Is.True);
        byte[] bytes = File.ReadAllBytes(path);
        // CLI metadata names are UTF-8: verify the runtime menu exists without Editor type references.
        string metadata = Encoding.UTF8.GetString(bytes);
        Assert.That(metadata, Does.Contain("DesktopDrivingMenu"));
        Assert.That(metadata, Does.Not.Contain("Drive424EditorConnection"));
        // Metadata user strings can begin on either byte alignment.
        Assert.That(Encoding.Unicode.GetString(bytes), Does.Not.Contain("Connect to PERRINN"));
        Assert.That(Encoding.Unicode.GetString(bytes, 1, bytes.Length - 1), Does.Not.Contain("Connect to PERRINN"));
    }
}
#endif
