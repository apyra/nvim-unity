using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Unity.CodeEditor;

namespace NvimUnity
{
    [InitializeOnLoad]
    public class NeovimEditor : IExternalCodeEditor
    {
        public static string DefaultApp => EditorPrefs.GetString("kScriptsDefaultApp");
        public static string OS = Utils.GetCurrentOS();
        public static string RootFolder = Utils.GetProjectRoot();

        private static Config config;
        private static bool needSaveConfig = false;
        private static bool debugging = false;

        private static string EditorName = "Neovim Code Editor";
        private static string Socket =>
            OS == "Windows" ? @"\\.\pipe\unity2025" :
            $"{Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)}/.cache/nvimunity.sock";

        static NeovimEditor()
        {
            CodeEditor.Register(new NeovimEditor());
            config = ConfigManager.LoadConfig();
            config.last_project = RootFolder;
            ConfigManager.SaveConfig(config);
        }

        public string GetDisplayName() => EditorName;

        public static bool IsNvimUnityDefaultEditor()
        {
            return string.Equals(DefaultApp, Utils.GetLauncherPath());
        }

        public static void Save()
        {
            if (needSaveConfig)
            {
                ConfigManager.SaveConfig(config);
                needSaveConfig = false;
            }
        }

        /// <summary>
        /// User-configured nvim binary path from config.json, or empty for auto-detect.
        /// </summary>
        public static string GetConfiguredNeovimPath()
        {
            return config?.neovim_path ?? "";
        }

        /// <summary>
        /// Stores a custom nvim path. Pass null or empty to go back to auto-detection.
        /// </summary>
        public static void SetConfiguredNeovimPath(string path)
        {
            if (config == null)
                config = ConfigManager.LoadConfig();

            config.neovim_path = path ?? "";
            needSaveConfig = true;
            Save();
        }

        public bool OpenProject(string path, int line, int column)
        {
            if (string.IsNullOrEmpty(path))
            {
                path = RootFolder;
            }
            else if (!Project.SupportsFile(path))
            {
                return false;
            }

            if (!IsNvimUnityDefaultEditor())
            {
                return false;
            }

            if (!Project.Exists())
                SyncAll();

            bool IsRunnigInNeovim = SocketChecker.IsSocketActive(Socket);

            if (line <= 0) line = 1;

            if (!IsRunnigInNeovim)
            {
                try
                {
                    if (OS == "Windows")
                    {
                        var psi = new ProcessStartInfo
                        {
                            FileName = DefaultApp,
                            Arguments = $"{path} {line}",
                            UseShellExecute = true,
                            CreateNoWindow = false,
                        };

                        if (debugging)
                            UnityEngine.Debug.Log($"[NvimUnity] Executing: {psi.FileName} {psi.Arguments}");

                        Process.Start(DefaultApp, $"{path} {line}");
                    }
                    else
                    {
                        // Original behavior for other OSes
                        ProcessStartInfo psi = Utils.BuildProcessStartInfo(DefaultApp, path, line);
                        if (debugging)
                            UnityEngine.Debug.Log($"[NvimUnity] Executing in terminal: {psi?.FileName} {psi?.Arguments}");

                        Process.Start(psi);
                    }
                    return true;
                }
                catch (Exception ex)
                {
                    UnityEngine.Debug.LogError($"[NvimUnity] Failed to start App: {ex.Message}");
                    UnityEngine.Debug.LogError($"[NvimUnity] Trace: {ex.StackTrace}");
                    return false;
                }
            }
            else
            {
                return OpenFile(path, line);
            }
        }

        public bool OpenFile(string filePath, int line)
        {
            try
            {
                // Escape the path so spaces and other Ex-special characters survive the trip
                // to the remote nvim instance. Previously a path like "Test project 2" was
                // split into several filenames and the file never opened.
                string cmd = $"<CMD>e +{line} {Utils.EscapeVimPath(filePath)}<CR>";
                string nvimArgs = $"--server {Socket} --remote-send \"{cmd}\"";
                string nvimPath = Utils.GetNeovimPath();

                var psi = new ProcessStartInfo
                {
                    FileName = nvimPath,
                    Arguments = nvimArgs,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };

                Process.Start(nvimPath, nvimArgs);
                return true;
            }
            catch (Exception ex)
            {
                UnityEngine.Debug.LogError($"[NvimUnity] Failed to start App: {ex.Message}");
                return false;
            }
        }

        public void OnGUI()
        {
            GUILayout.Space(10);

            EditorGUILayout.BeginHorizontal();

            GUILayout.Label("Project Files", EditorStyles.boldLabel);

            if (GUILayout.Button("Regenerate project files"))
            {
                SyncAll();
            }

            EditorGUILayout.EndHorizontal();

            GUILayout.Space(10);
        }

        public void Initialize(string editorInstallationPath)
        {
            // Not used by NvimUnity, but required by interface
        }

        public CodeEditor.Installation[] Installations => new[]
        {
            new CodeEditor.Installation
            {
                Name = EditorName,
                // Must never be null: Unity's CodeEditor.AddIfPathExists() calls
                // Dictionary.ContainsKey(path) and throws ArgumentNullException on a null key,
                // which breaks / hangs the Preferences window (upstream issues #39 / #41).
                Path = Utils.GetLauncherPathOrFallback()
            }
        };

        public void SyncAll()
        {
            AssetDatabase.Refresh();
            Project.GenerateAll();
        }

        /// <summary>
        /// Static entry point for UI that has no NeovimEditor instance handy.
        /// </summary>
        public static void SyncAllStatic()
        {
            AssetDatabase.Refresh();
            Project.GenerateAll();
        }

        public void SyncIfNeeded(string[] addedFiles, string[] deletedFiles, string[] movedFiles, string[] movedFromFiles, string[] importedFiles)
        {
            if (!Project.Exists())
            {
                SyncAll();
                return;
            }

            if (Project.HasFilesBeenDeletedOrMoved())
            {
                Project.GenerateCompileIncludes();
                return;
            }

            var fileList = addedFiles.Concat(importedFiles);

            bool hasCsInAssets =
            fileList.Any(path =>
                    path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) &&
                    Utils.IsInAssetsFolder(path));

            if (hasCsInAssets)
            {
                if (Project.NeedRegenerateCompileIncludes(fileList.ToList()))
                    Project.GenerateCompileIncludes();
            }
        }

        public bool TryGetInstallationForPath(string path, out CodeEditor.Installation installation)
        {
            if (path == Utils.GetLauncherPath())
            {
                installation = new CodeEditor.Installation
                {
                    Name = EditorName,
                    Path = Utils.GetLauncherPathOrFallback()
                };
                return true;
            }

            installation = default;
            return false;
        }
    }
}

