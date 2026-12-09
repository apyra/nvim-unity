using UnityEditor;
using UnityEngine;
using System.Collections.Generic;

namespace NvimUnity
{
    public static class NeovimPreferences
    {
        private static bool prefsLoaded = false;
        private static string preferredTerminal = "";
        private static Dictionary<string, string> availableTerminals = new Dictionary<string, string>
        {
#if UNITY_EDITOR_LINUX
            ["xdg-terminal-exec"] = "",
            ["kitty"] = "",
#else   
            ["xdg-terminal-exec"] = "-e",
#endif
            ["ghostty"] = "-e", // Binary
            // More terminals can be added
        };

        [SettingsProvider]
        public static SettingsProvider CreateNvimUnitySettingsProvider()
        {
            return new SettingsProvider("Preferences/NvimUnity", SettingsScope.User)
            {
                label = "Neovim Settings",
                guiHandler = (searchContext) =>
                {
                    if (!prefsLoaded)
                    {
                        preferredTerminal = EditorPrefs.GetString("NvimUnity_PreferredTerminal", "");
                        prefsLoaded = true;
                    }

                    EditorGUILayout.Space();
                    EditorGUILayout.LabelField("Terminal Settings", EditorStyles.boldLabel);

                    // Get available terminals
                    var terminalNames = availableTerminals.Keys;
                    var options = new List<string> { "Autodetect" };
                    options.AddRange(terminalNames);

                    // Get current selection
                    int selectedIndex = Mathf.Max(0, options.IndexOf(
                        string.IsNullOrEmpty(preferredTerminal) ?
                        "Autodetect" : preferredTerminal));

                    // Draw the dropdown
                    selectedIndex = EditorGUILayout.Popup("Preferred Terminal", selectedIndex, options.ToArray());

                    // Save if changed
                    string newSelection = selectedIndex == 0 ? "" : options[selectedIndex];
                    if (newSelection != preferredTerminal)
                    {
                        preferredTerminal = newSelection;
                        EditorPrefs.SetString("NvimUnity_PreferredTerminal", preferredTerminal);
                    }

                    EditorGUILayout.Space();
                    EditorGUILayout.LabelField("Neovim Binary", EditorStyles.boldLabel);

                    EditorGUILayout.HelpBox(
                        "Leave empty to auto-detect nvim. Set this if nvim is installed in a " +
                        "non-standard location or you have several nvim binaries.",
                        MessageType.None);

                    string current = NeovimEditor.GetConfiguredNeovimPath();

                    EditorGUILayout.BeginHorizontal();
                    string edited = EditorGUILayout.TextField("Neovim Path", current);
                    if (GUILayout.Button("Browse...", GUILayout.Width(90)))
                    {
                        string startDir = string.IsNullOrEmpty(current)
                            ? ""
                            : System.IO.Path.GetDirectoryName(current);

                        string picked = EditorUtility.OpenFilePanel("Select nvim executable", startDir, "exe");
                        if (!string.IsNullOrEmpty(picked))
                            edited = picked;
                    }
                    EditorGUILayout.EndHorizontal();

                    if (edited != current)
                        NeovimEditor.SetConfiguredNeovimPath(edited.Trim());

                    // Show what will actually be used, so misconfiguration is visible immediately.
                    string resolved = Utils.GetNeovimPath();
                    bool resolvedExists = System.IO.File.Exists(resolved);

                    EditorGUILayout.LabelField("Resolved", resolved);
                    if (!resolvedExists)
                    {
                        EditorGUILayout.HelpBox(
                            $"'{resolved}' was not found. Open-on-script will fail until this points at a real nvim binary.",
                            MessageType.Warning);
                    }

                    EditorGUILayout.Space();

                    if (GUILayout.Button("Regenerate Project Files"))
                        NeovimEditor.SyncAllStatic();
                },

                keywords = new HashSet<string>(new[] { "Neovim", "Terminal", "Editor", "Path" })
            };
        }

        public static string GetPreferredTerminal()
        {
            return EditorPrefs.GetString("NvimUnity_PreferredTerminal", "");
        }

        public static List<string> GetAvailableTerminalNames()
        {
            var terminalNames = new List<string>(availableTerminals.Keys);
            terminalNames.Sort();
            return terminalNames;
        }

        public static Dictionary<string, string> GetAvailableTerminals()
        {
            return availableTerminals;
        }
    }
}
