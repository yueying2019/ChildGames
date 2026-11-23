using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace SmallGames.Editor
{
    /// <summary>命令行 / 菜单打 Android APK。菜单：SmallGames/构建 Android APK</summary>
    public static class AndroidBatchBuild
    {
        const string ApkPath = "Builds/Android/ChildGames.apk";

        [MenuItem("SmallGames/构建 Android APK")]
        public static void BuildFromMenu()
        {
            var ok = BuildInternal(false);
            EditorUtility.DisplayDialog(
                "Android 打包",
                ok ? "完成：\n" + Path.GetFullPath(ApkPath) : "失败，请看 Console / 日志。",
                "确定");
        }

        /// <summary>batchmode：-executeMethod SmallGames.Editor.AndroidBatchBuild.BuildCli</summary>
        public static void BuildCli()
        {
            var ok = BuildInternal(true);
            EditorApplication.Exit(ok ? 0 : 1);
        }

        static bool BuildInternal(bool batch)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ApkPath) ?? "Builds/Android");
            EditorUserBuildSettings.buildAppBundle = false;
            EditorUserBuildSettings.androidBuildSystem = AndroidBuildSystem.Gradle;

            var scenes = EditorBuildSettings.scenes;
            var enabled = 0;
            for (var i = 0; i < scenes.Length; i++)
            {
                if (scenes[i].enabled)
                    enabled++;
            }

            if (enabled == 0)
            {
                Debug.LogError("[AndroidBatchBuild] Build Settings 没有启用场景。");
                return false;
            }

            var paths = new string[enabled];
            var n = 0;
            for (var i = 0; i < scenes.Length; i++)
            {
                if (!scenes[i].enabled)
                    continue;
                paths[n++] = scenes[i].path;
            }

            var opts = new BuildPlayerOptions
            {
                scenes = paths,
                locationPathName = ApkPath,
                target = BuildTarget.Android,
                options = BuildOptions.CompressWithLz4HC
            };

            Debug.Log("[AndroidBatchBuild] 开始打包 → " + Path.GetFullPath(ApkPath));
            var report = BuildPipeline.BuildPlayer(opts);
            var summary = report.summary;
            if (summary.result == BuildResult.Succeeded)
            {
                Debug.Log("[AndroidBatchBuild] 成功 size=" + summary.totalSize + " 用时=" + summary.totalTime);
                return true;
            }

            Debug.LogError("[AndroidBatchBuild] 失败 result=" + summary.result + " errors=" + summary.totalErrors);
            return false;
        }
    }
}
