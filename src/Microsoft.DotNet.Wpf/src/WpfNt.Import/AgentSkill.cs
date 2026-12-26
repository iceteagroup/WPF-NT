// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Text;

namespace WpfNt.Import;

/// <summary>
/// The skill for AI agents (skills/wpf-nt-import/SKILL.md of this repository, embedded in the tool): how to import an
/// application and finish it. <c>wpf-nt-import install-skill</c> writes it into the user's skills folders of the agents
/// found, <c>uninstall-skill</c> removes it. A SKILL.md without <see cref="Marker"/> is the user's: never changed.
/// </summary>
internal static class AgentSkill
{
    /// <summary>The skill's name: its folder in a skills folder, and the name in its front matter.</summary>
    public const string Name = "wpf-nt-import";

    /// <summary>The text that marks a SKILL.md as this tool's.</summary>
    public const string Marker = "<!-- The wpf-nt-import skill, ";

    /// <summary>
    /// The user's skills folders: Claude Code's; Copilot's (VS Code, Visual Studio, Copilot CLI); and the shared one the
    /// others read (Cursor, Codex, Gemini CLI, Junie). The same as the WPF NT designer's, which installs the wpf-nt skill.
    /// </summary>
    public static IReadOnlyList<SkillFolder> Known(string home, string? localAppData)
    {
        bool Has(string folder) => Directory.Exists(Path.Combine(home, folder));
        bool visualStudio = !string.IsNullOrEmpty(localAppData) && Directory.Exists(Path.Combine(localAppData, "Microsoft", "VisualStudio"));
        return new SkillFolder[]
        {
            new("Claude Code", Path.Combine(home, ".claude", "skills"), Has(".claude") || File.Exists(Path.Combine(home, ".claude.json")), ArgumentHint: true),
            new("GitHub Copilot", Path.Combine(home, ".copilot", "skills"), Has(".copilot") || Has(".vscode") || visualStudio),
            new("Cursor, Codex, Gemini CLI, Junie", Path.Combine(home, ".agents", "skills"), Has(".agents") || Has(".cursor") || Has(".codex") || Has(".gemini") || Has(".junie")),
        };
    }

    /// <summary>The skill's text.</summary>
    public static string Content()
    {
        using Stream stream = typeof(AgentSkill).Assembly.GetManifestResourceStream("SKILL.md")
            ?? throw new InvalidOperationException("The tool has no embedded SKILL.md.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd().Replace("\r\n", "\n", StringComparison.Ordinal);
    }

    /// <summary>
    /// <c>install-skill [folder]</c> and <c>uninstall-skill [folder]</c>: in the folders of the agents found, or in the
    /// skills folder named (a project's <c>.claude/skills</c>, another agent's). Returns the exit code.
    /// </summary>
    public static int Run(string[] args, string home, string? localAppData, TextWriter output, TextWriter error)
    {
        bool remove = args[0] == "uninstall-skill";
        if (args.Length > 2 || (args.Length == 2 && args[1].StartsWith('-')))
        {
            error.WriteLine($"wpf-nt-import: usage: wpf-nt-import {args[0]} [skills folder]");
            return 1;
        }

        List<SkillFolder> folders = args.Length == 2
            ? new List<SkillFolder> { new("this folder", Path.GetFullPath(args[1]), true) }
            : Known(home, localAppData).Where(f => f.Found).ToList();
        if (folders.Count == 0)
        {
            error.WriteLine($"wpf-nt-import: no agent found in {home} (Claude Code, GitHub Copilot, Cursor, Codex, Gemini CLI, Junie). Name its skills folder: wpf-nt-import {args[0]} <skills folder>");
            return 1;
        }

        int done = 0;
        foreach (SkillFolder folder in folders)
        {
            done += Apply(folder, remove, output, error) ? 1 : 0;
        }

        if (done > 0 && !remove)
        {
            output.WriteLine("Start a new session of your agent and ask it, for example: import MyApp to WPF NT");
            if (folders.Any(f => f.ArgumentHint))
            {
                output.WriteLine("In Claude Code it is also a command: /wpf-nt-import MyApp");
            }
        }

        return done == folders.Count ? 0 : 2;
    }

    private static bool Apply(SkillFolder folder, bool remove, TextWriter output, TextWriter error)
    {
        string directory = Path.Combine(folder.Path, Name);
        string file = Path.Combine(directory, "SKILL.md");
        try
        {
            string? before = File.Exists(file) ? File.ReadAllText(file) : null;
            if (before is not null && !before.Contains(Marker, StringComparison.Ordinal))
            {
                error.WriteLine($"{folder.Agents}: {file} is not this tool's, and stays as it is");
                return false;
            }

            if (remove)
            {
                if (before is not null)
                {
                    File.Delete(file);
                    if (!Directory.EnumerateFileSystemEntries(directory).Any())
                    {
                        Directory.Delete(directory);
                    }
                }

                output.WriteLine($"{folder.Agents}: {(before is null ? "not installed" : "removed " + file)}");
                return true;
            }

            string content = Content();
            if (folder.ArgumentHint)
            {
                content = content.Replace("name: " + Name + "\n", "name: " + Name + "\nargument-hint: \"[path to the project]\"\n", StringComparison.Ordinal);
            }

            if (before != content)
            {
                Directory.CreateDirectory(directory);
                string temp = file + ".tmp";
                File.WriteAllText(temp, content, new UTF8Encoding(false));
                File.Move(temp, file, overwrite: true);
            }

            output.WriteLine($"{folder.Agents}: {(before is null ? "installed" : before == content ? "up to date" : "updated")} {file}");
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            error.WriteLine($"{folder.Agents}: {file}: {e.Message}");
            return false;
        }
    }
}

/// <summary>
/// A user's skills folder: the agents that read it, its path, whether one of them is there; and whether they show an
/// argument-hint (Claude Code, where a skill is a command too). It is not in the skill's own text: an upload of the
/// download to claude.ai refuses front matter that is not in the Agent Skills specification.
/// </summary>
internal sealed record SkillFolder(string Agents, string Path, bool Found, bool ArgumentHint = false);
