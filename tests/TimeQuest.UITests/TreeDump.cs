using System.Text;
using FlaUI.Core.AutomationElements;

namespace TimeQuest.UITests;

public class TreeDump
{
    [Fact(Skip = "Exploration helper: remove Skip to print the UI tree to TestResults/tree.txt")]
    public void Dump()
    {
        using var s = new AppSession("signed-out", fresh: true);
        s.Find("SubmitButton");
        var sb = new StringBuilder();
        void Walk(AutomationElement e, int depth)
        {
            sb.AppendLine($"{new string(' ', depth * 2)}{e.ControlType} id='{e.Properties.AutomationId.ValueOrDefault}' name='{e.Properties.Name.ValueOrDefault}' class='{e.Properties.ClassName.ValueOrDefault}'");
            foreach (var c in e.FindAllChildren()) Walk(c, depth + 1);
        }
        Walk(s.Window, 0);
        Directory.CreateDirectory(Path.GetDirectoryName(AppSession.ScreenshotDir)!);
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(AppSession.ScreenshotDir)!, "tree.txt"), sb.ToString());
    }
}
