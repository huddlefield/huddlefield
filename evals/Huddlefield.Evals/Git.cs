using System.ComponentModel;
using System.Diagnostics;

namespace Huddlefield.Evals;

/// <summary>Read-only git queries for the eval gate: the tracked files it hashes and the commit it records.</summary>
internal static class Git
{
    /// <summary>The standard output of <c>git -C root args</c>, or null when git is missing or the command fails.</summary>
    public static string? Run(string root, params string[] args)
    {
        try
        {
            using var git = Process.Start(new ProcessStartInfo("git", ["-C", root, .. args])
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                // git writes paths as UTF-8; the Windows console code page would garble non-ASCII names.
                StandardOutputEncoding = System.Text.Encoding.UTF8,
                UseShellExecute = false,
            });
            if (git is null)
            {
                return null;
            }

            var errors = git.StandardError.ReadToEndAsync();
            var output = git.StandardOutput.ReadToEnd();
            git.WaitForExit();
            _ = errors.Result;
            return git.ExitCode == 0 ? output : null;
        }
        catch (Win32Exception)
        {
            return null;
        }
    }
}
