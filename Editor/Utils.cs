using System;
using System.IO;
using System.Diagnostics;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace NvimUnity
{
    public static class Utils
    {
        public static string GetCurrentOS()
        {
#if UNITY_EDITOR_WIN
            return "Windows";
#elif UNITY_EDITOR_OSX
            return "OSX";
#else
            return "Linux";
#endif
        }

        public static string GetUnityInstallRoot()
        {
            string editorExe = EditorApplication.applicationPath;
            string editorDir = Path.GetDirectoryName(editorExe);
            string root = Path.GetDirectoryName(editorDir); // Up in editor folder
            return root;
        }

        public static string GetProjectRoot()
        {
            return Path.GetDirectoryName(Application.dataPath);
        }

        public static string NormalizePath(string path)
        {
#if UNITY_EDITOR_WIN
            return path.Replace("/", "\\");
#else
            return path.Replace("\\", "/");
#endif
        }

        public static bool IsInAssetsFolder(string path)
        {
            return path.Replace('\\', '/').Contains("Assets/");
        }

        //-------------- Launcher --------------

        public static string GetNeovimPath()
        {
            // 1) Explicit user configuration wins (config.json -> "neovim_path").
            string configured = NeovimEditor.GetConfiguredNeovimPath();
            if (!string.IsNullOrEmpty(configured) && File.Exists(configured))
                return configured;

            // 2) Environment variable, handy for CI / portable installs.
            string fromEnv = Environment.GetEnvironmentVariable("NVIM_PATH");
            if (!string.IsNullOrEmpty(fromEnv) && File.Exists(fromEnv))
                return fromEnv;

#if UNITY_EDITOR_WIN
            string path = @"C:\Program Files\Neovim\bin\nvim.exe";
            if (File.Exists(path))
                return path;
            return "nvim";
#else
            string[] possiblePaths = new[]
            {
                "/usr/bin/nvim",
                "/usr/local/bin/nvim", // Usual in Intel macOS e Linux
                "/opt/homebrew/bin/nvim", // Apple Silicon (M1/M2)
                "/snap/bin/nvim", // Linux Snap
                "/run/current-system/sw/bin/nvimunity",
                Path.Combine("/etc/profiles/per-user", Environment.UserName, "bin/nvimunity"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nix-profile/bin/nvimunity"),
            };

            foreach (var p in possiblePaths)
            {
                if (File.Exists(p))
                    return p;
            }

            return "nvim"; // PATH fallback
#endif
        }

        public static string GetLauncherPath()
        {
            string launcherPath = Environment.GetEnvironmentVariable("NVIMUNITY_PATH");

            if (string.IsNullOrEmpty(launcherPath))
            {
#if UNITY_EDITOR_WIN
                // Windows fallbacks
                string[] fallbackPaths = new[]
                {
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "NvimUnity", "NvimUnity.exe"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "NvimUnity", "NvimUnity.exe"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NvimUnity", "NvimUnity.exe")
                };

                return fallbackPaths.FirstOrDefault(File.Exists);
#else
                // Linux/macOS fallbacks
                string[] fallbackPaths = new[]
                {
                    "/usr/bin/nvimunity",
                    "/usr/local/bin/nvimunity",
                    "/opt/nvimunity/nvimunity.sh",
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "NvimUnity.AppImage"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local/bin/nvimunity"),
                    "/Applications/NvimUnity.app/Contents/MacOS/nvimunity",
                    "/run/current-system/sw/bin/nvimunity",
                    Path.Combine("/etc/profiles/per-user", Environment.UserName, "bin/nvimunity"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nix-profile/bin/nvimunity"),
                };

                var path = fallbackPaths.FirstOrDefault(File.Exists);

                return path;
#endif
            }

#if UNITY_EDITOR_WIN
            return Path.Combine(launcherPath, "NvimUnity.exe");
#else
            return launcherPath;
#endif
        }

        /// <summary>
        /// Never-null variant of <see cref="GetLauncherPath"/>.
        ///
        /// Unity's CodeEditor.AddIfPathExists() does a Dictionary.ContainsKey(path) on the
        /// Installation.Path we hand it. A null key throws ArgumentNullException, which
        /// either spams the console or hard-locks the Preferences window
        /// (upstream issues #39 / #41). Always return a usable string instead.
        /// </summary>
        public static string GetLauncherPathOrFallback()
        {
            string path = GetLauncherPath();

            if (!string.IsNullOrEmpty(path))
                return path;

#if UNITY_EDITOR_WIN
            // Point at the canonical install location even when nothing is there yet.
            // Unity only needs a non-null key; a missing path simply won't be offered.
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                "NvimUnity", "NvimUnity.exe");
#else
            return "/usr/local/bin/nvimunity";
#endif
        }

        /// <summary>
        /// True when the launcher was actually found on disk. Use this before acting on the
        /// path returned by <see cref="GetLauncherPathOrFallback"/>.
        /// </summary>
        public static bool LauncherExists()
        {
            string path = GetLauncherPath();
            return !string.IsNullOrEmpty(path) && File.Exists(path);
        }

        public static void EnsureLauncherExecutable()
        {
#if !UNITY_EDITOR_WIN
            try
            {
                string path = GetLauncherPath();
                if (File.Exists(path))
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = "/bin/chmod",
                        Arguments = $"+x \"{path}\"",
                        UseShellExecute = false,
                        CreateNoWindow = true
                    });
                }
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogWarning("[NvimUnity] Failed to chmod launcher: " + e.Message);
            }
#endif
        }

        public static ProcessStartInfo BuildProcessStartInfo(string defaultApp, string path, int line)
        {
#if UNITY_EDITOR_WIN
            return null;
#else
            string preferredTerminal = NeovimPreferences.GetPreferredTerminal();

            string fileName = null;
            string args = null;

            Dictionary<string, string> terminals = NeovimPreferences.GetAvailableTerminals();

            if (terminals.TryGetValue(preferredTerminal, out var cmdPrefix) && ExistsOnPath(preferredTerminal))
            {
                fileName = preferredTerminal;
                args = $"{cmdPrefix} {defaultApp} \"{path}\" +{line}";
            } 
            else
            {
                foreach (var term in terminals)
                {
                    if (!ExistsOnPath(term.Key))
                        continue;

                    fileName = term.Key;
                    args = $"{term.Value} {defaultApp} \"{path}\" +{line}";
                    break;
                }
            }

            if (fileName == null || args == null) {
                UnityEngine.Debug.LogError("[NvimUnity] failed to find terminal");
                return null;
            }

            return new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = args,
                UseShellExecute = true,
                CreateNoWindow = false
            };
#endif
        }

        public static bool ExistsOnPath(string fileName)
        {
            return GetFullPath(fileName) != null;
        }

        /// <summary>
        /// Escapes a path for use inside a Vim Ex command (the ":e" argument).
        ///
        /// Without this, a path containing spaces ("Test project 2") is split into several
        /// filenames by the remote nvim instance and the file never opens.
        ///
        /// Backslashes are deliberately NOT escaped: on Windows they are the path separator,
        /// and Vim's Ex parser already treats a backslash before an ordinary character as a
        /// literal. Escaping them would turn D:\Unity into D:\\Unity and break the path.
        /// </summary>
        public static string EscapeVimPath(string path)
        {
            if (string.IsNullOrEmpty(path))
                return path;

            // Only characters that would actually terminate or split the Ex argument.
            // '|' starts a new command, '"' starts a comment, and whitespace splits args.
            const string specials = " \t\"|";

            var sb = new StringBuilder(path.Length + 8);
            foreach (char c in path)
            {
                if (specials.IndexOf(c) >= 0)
                    sb.Append('\\');
                sb.Append(c);
            }

            return sb.ToString();
        }

        public static string GetFullPath(string fileName)
        {
            if (File.Exists(fileName))
                return Path.GetFullPath(fileName);

            var values = Environment.GetEnvironmentVariable("PATH");
            foreach (var path in values.Split(Path.PathSeparator))
            {
                var fullPath = Path.Combine(path, fileName);
                if (File.Exists(fullPath))
                    return fullPath;
            }
            return null;
        }
    }
}

