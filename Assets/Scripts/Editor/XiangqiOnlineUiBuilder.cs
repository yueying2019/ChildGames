using System.IO;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;
using UnityEngine;
using UnityEngine.UI;

namespace SmallGames.Editor
{
    /// <summary>
    /// 生成联机昵称弹窗、对战开场弹窗，并给设置页补昵称行。
    /// 菜单：SmallGames/生成象棋联机UI
    /// </summary>
    public static class XiangqiOnlineUiBuilder
    {
        const string NicknamePath = "Assets/Content/UI/XiangqiNickname.prefab";
        const string MatchupPath = "Assets/Content/UI/XiangqiMatchup.prefab";
        const string SettingsPath = "Assets/Content/UI/Settings.prefab";
        const string Grey = "Assets/UI/PNG/Grey/Default/button_rectangle_border.png";
        const string Green = "Assets/UI/PNG/Green/Default/button_rectangle_border.png";
        const string Red = "Assets/UI/PNG/Red/Default/button_rectangle_border.png";
        const string VsPath = "Assets/Content/UI/xiangqi_vs.png";
        const string FlamePath = "Assets/Content/UI/xiangqi_flame.png";

        [MenuItem("SmallGames/生成象棋联机UI")]
        public static void BuildFromMenu()
        {
            EnsureSprite(VsPath);
            EnsureSprite(FlamePath);
            Directory.CreateDirectory("Assets/Content/UI");
            var nick = BuildNickname();
            var match = BuildMatchup();
            var settingsOk = PatchSettings();
            MarkAddressable(NicknamePath, "UI/XiangqiNickname");
            MarkAddressable(MatchupPath, "UI/XiangqiMatchup");
            ContentIndexBuilder.Apply();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Selection.activeObject = nick;
            EditorUtility.DisplayDialog(
                "象棋联机UI",
                "已生成：\n- XiangqiNickname\n- XiangqiMatchup\n设置昵称行：" + (settingsOk ? "已添加/已存在" : "跳过") + "\n请再执行一次「刷新内容索引」如有需要。",
                "确定");
            Debug.Log("[象棋联机UI] nickname=" + nick + " matchup=" + match);
        }

        /// <summary>batchmode：-executeMethod SmallGames.Editor.XiangqiOnlineUiBuilder.PatchSettingsCli</summary>
        public static void PatchSettingsCli()
        {
            var ok = PatchSettings();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[Settings] 昵称行=" + (ok ? "已添加/已存在" : "失败"));
            EditorApplication.Exit(ok ? 0 : 1);
        }

        static GameObject BuildNickname()
        {
            var root = new GameObject("XiangqiNickname", typeof(RectTransform));
            var rootRect = root.GetComponent<RectTransform>();
            UIViewFactory.StretchFull(rootRect);
            var panel = root.AddComponent<XiangqiNicknamePanel>();
            var group = root.AddComponent<CanvasGroup>();

            var dim = MakeImage("Dim", rootRect, null, true);
            dim.color = UIStyle.Overlay;
            UIViewFactory.StretchFull(dim.rectTransform);
            panel.DimButton = dim.gameObject.AddComponent<Button>();
            panel.DimButton.targetGraphic = dim;

            var window = MakeImage("Window", rootRect, Grey, false);
            var windowRect = window.rectTransform;
            windowRect.anchorMin = new Vector2(0.5f, 0.5f);
            windowRect.anchorMax = new Vector2(0.5f, 0.5f);
            windowRect.pivot = new Vector2(0.5f, 0.5f);
            windowRect.sizeDelta = new Vector2(620f, 420f);
            windowRect.anchoredPosition = Vector2.zero;
            window.type = Image.Type.Sliced;

            panel.TitleText = Label(windowRect, "Title", "设置昵称", 44, UIStyle.TextMain,
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(500f, UIStyle.TextBoxHeight(44)), new Vector2(0f, -36f), TextAnchor.MiddleCenter);

            panel.HintText = Label(windowRect, "Hint", "联机需要昵称，最多8个字", 22, UIStyle.TextMuted,
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(520f, UIStyle.TextBoxHeight(22)), new Vector2(0f, -100f), TextAnchor.MiddleCenter);

            var inputBg = MakeImage("InputBg", windowRect, Grey, true);
            inputBg.type = Image.Type.Sliced;
            inputBg.color = Color.white;
            var inputRect = inputBg.rectTransform;
            inputRect.anchorMin = new Vector2(0.5f, 0.5f);
            inputRect.anchorMax = new Vector2(0.5f, 0.5f);
            inputRect.sizeDelta = new Vector2(480f, 72f);
            inputRect.anchoredPosition = new Vector2(0f, 20f);

            var placeholder = Label(inputRect, "Placeholder", "输入昵称", 26, UIStyle.TextMuted,
                Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f),
                Vector2.zero, Vector2.zero, TextAnchor.MiddleLeft);
            placeholder.raycastTarget = false;
            var phRect = placeholder.rectTransform;
            phRect.offsetMin = new Vector2(24f, 0f);
            phRect.offsetMax = new Vector2(-24f, 0f);

            var inputText = Label(inputRect, "Text", "", 26, UIStyle.TextMain,
                Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f),
                Vector2.zero, Vector2.zero, TextAnchor.MiddleLeft);
            inputText.supportRichText = false;
            var txRect = inputText.rectTransform;
            txRect.offsetMin = new Vector2(24f, 0f);
            txRect.offsetMax = new Vector2(-24f, 0f);

            var input = inputBg.gameObject.AddComponent<InputField>();
            input.textComponent = inputText;
            input.placeholder = placeholder;
            input.characterLimit = PlayerNickname.MaxLength;
            input.contentType = InputField.ContentType.Standard;
            input.lineType = InputField.LineType.SingleLine;
            panel.NicknameInput = input;

            var confirm = MakeImage("Confirm", windowRect, Green, true);
            confirm.type = Image.Type.Sliced;
            var confirmRect = confirm.rectTransform;
            confirmRect.anchorMin = new Vector2(0.5f, 0f);
            confirmRect.anchorMax = new Vector2(0.5f, 0f);
            confirmRect.pivot = new Vector2(0.5f, 0f);
            confirmRect.sizeDelta = new Vector2(240f, 74f);
            confirmRect.anchoredPosition = new Vector2(-130f, 36f);
            panel.ConfirmButton = confirm.gameObject.AddComponent<Button>();
            panel.ConfirmButton.targetGraphic = confirm;
            Label(confirmRect, "Label", "确定", 36, UIStyle.SlotEmpty,
                Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f),
                Vector2.zero, Vector2.zero, TextAnchor.MiddleCenter);

            var close = MakeImage("Close", windowRect, Red, true);
            close.type = Image.Type.Sliced;
            var closeRect = close.rectTransform;
            closeRect.anchorMin = new Vector2(0.5f, 0f);
            closeRect.anchorMax = new Vector2(0.5f, 0f);
            closeRect.pivot = new Vector2(0.5f, 0f);
            closeRect.sizeDelta = new Vector2(240f, 74f);
            closeRect.anchoredPosition = new Vector2(130f, 36f);
            panel.CloseButton = close.gameObject.AddComponent<Button>();
            panel.CloseButton.targetGraphic = close;
            Label(closeRect, "Label", "取消", 36, UIStyle.SlotEmpty,
                Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f),
                Vector2.zero, Vector2.zero, TextAnchor.MiddleCenter);

            group.alpha = 1f;
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, NicknamePath);
            Object.DestroyImmediate(root);
            return prefab;
        }

        static GameObject BuildMatchup()
        {
            var root = new GameObject("XiangqiMatchup", typeof(RectTransform));
            var rootRect = root.GetComponent<RectTransform>();
            UIViewFactory.StretchFull(rootRect);
            var panel = root.AddComponent<XiangqiMatchupPanel>();
            panel.RootGroup = root.AddComponent<CanvasGroup>();
            panel.RootGroup.blocksRaycasts = true;
            panel.RootGroup.interactable = false;

            var dim = MakeImage("Dim", rootRect, null, true);
            dim.color = new Color(0f, 0f, 0f, 0.72f);
            UIViewFactory.StretchFull(dim.rectTransform);

            var vsRoot = UIViewFactory.CreateRect("Vs", rootRect);
            vsRoot.anchorMin = new Vector2(0.5f, 0.5f);
            vsRoot.anchorMax = new Vector2(0.5f, 0.5f);
            vsRoot.pivot = new Vector2(0.5f, 0.5f);
            vsRoot.sizeDelta = new Vector2(440f, 440f);
            vsRoot.anchoredPosition = Vector2.zero;
            panel.VsRoot = vsRoot;
            var vs = MakeImage("VsImage", vsRoot, VsPath, false);
            UIViewFactory.StretchFull(vs.rectTransform);
            vs.preserveAspect = true;
            vs.raycastTarget = false;
            panel.VsImage = vs;

            var localRoot = UIViewFactory.CreateRect("LocalName", rootRect);
            localRoot.anchorMin = new Vector2(0.5f, 0.5f);
            localRoot.anchorMax = new Vector2(0.5f, 0.5f);
            localRoot.pivot = new Vector2(1f, 0.5f);
            localRoot.sizeDelta = new Vector2(380f, 120f);
            localRoot.anchoredPosition = new Vector2(-200f, 155f);
            panel.LocalNameRoot = localRoot;
            panel.LocalNameText = Label(localRoot, "Text", "我", 78, UIStyle.Accent,
                Vector2.zero, Vector2.one, new Vector2(1f, 0.5f),
                Vector2.zero, Vector2.zero, TextAnchor.MiddleRight);
            panel.LocalNameText.fontStyle = FontStyle.Bold;

            var peerRoot = UIViewFactory.CreateRect("PeerName", rootRect);
            peerRoot.anchorMin = new Vector2(0.5f, 0.5f);
            peerRoot.anchorMax = new Vector2(0.5f, 0.5f);
            peerRoot.pivot = new Vector2(0f, 0.5f);
            peerRoot.sizeDelta = new Vector2(380f, 120f);
            peerRoot.anchoredPosition = new Vector2(200f, -155f);
            panel.PeerNameRoot = peerRoot;
            panel.PeerNameText = Label(peerRoot, "Text", "对手", 78, UIStyle.AccentGreen,
                Vector2.zero, Vector2.one, new Vector2(0f, 0.5f),
                Vector2.zero, Vector2.zero, TextAnchor.MiddleLeft);
            panel.PeerNameText.fontStyle = FontStyle.Bold;

            var spots = new[]
            {
                new Vector2(-185f, 95f),
                new Vector2(-140f, 145f),
                new Vector2(-95f, 75f),
                new Vector2(-220f, 40f),
                new Vector2(95f, -75f),
                new Vector2(140f, -145f),
                new Vector2(185f, -95f),
                new Vector2(220f, -40f),
                new Vector2(-70f, -165f),
                new Vector2(70f, 165f)
            };
            var flames = new RectTransform[spots.Length];
            for (var i = 0; i < spots.Length; i++)
            {
                var flameRoot = UIViewFactory.CreateRect("Flame" + i, rootRect);
                flameRoot.anchorMin = new Vector2(0.5f, 0.5f);
                flameRoot.anchorMax = new Vector2(0.5f, 0.5f);
                flameRoot.pivot = new Vector2(0.5f, 0.2f);
                var scale = i % 3 == 0 ? 1.15f : (i % 3 == 1 ? 0.9f : 1f);
                flameRoot.sizeDelta = new Vector2(100f * scale, 140f * scale);
                flameRoot.anchoredPosition = spots[i];
                var flame = MakeImage("Img", flameRoot, FlamePath, false);
                UIViewFactory.StretchFull(flame.rectTransform);
                flame.preserveAspect = true;
                flame.raycastTarget = false;
                flames[i] = flameRoot;
            }

            panel.FlameRoots = flames;
            panel.VsSprite = LoadSprite(VsPath);
            panel.FlameSprite = LoadSprite(FlamePath);
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, MatchupPath);
            Object.DestroyImmediate(root);
            return prefab;
        }

        static bool PatchSettings()
        {
            if (!File.Exists(SettingsPath))
                return false;
            var root = PrefabUtility.LoadPrefabContents(SettingsPath);
            var panel = root.GetComponent<SettingsPanel>();
            if (panel == null)
            {
                PrefabUtility.UnloadPrefabContents(root);
                return false;
            }

            if (panel.NicknameInput != null)
            {
                PrefabUtility.UnloadPrefabContents(root);
                return true;
            }

            var window = root.transform.Find("Window");
            if (window == null)
            {
                PrefabUtility.UnloadPrefabContents(root);
                return false;
            }

            Transform template = null;
            for (var i = 0; i < window.childCount; i++)
            {
                var child = window.GetChild(i);
                if (child.name.IndexOf("Row", System.StringComparison.Ordinal) >= 0)
                {
                    template = child;
                    break;
                }
            }

            if (template == null)
            {
                PrefabUtility.UnloadPrefabContents(root);
                Debug.LogWarning("[象棋联机UI] 设置页没有可复制的 Row。");
                return false;
            }

            var windowRect = window as RectTransform;
            if (windowRect != null && windowRect.sizeDelta.y < 880f)
                windowRect.sizeDelta = new Vector2(windowRect.sizeDelta.x, 880f);

            var row = Object.Instantiate(template, window);
            row.name = "昵称Row";
            // 紧挨标题下方，避免盖住音乐行。
            var title = window.Find("Title");
            row.SetSiblingIndex(title != null ? title.GetSiblingIndex() + 1 : 0);
            var rowRect = row.GetComponent<RectTransform>();
            if (rowRect != null)
            {
                rowRect.anchorMin = new Vector2(0.5f, 0.5f);
                rowRect.anchorMax = new Vector2(0.5f, 0.5f);
                rowRect.pivot = new Vector2(0.5f, 0.5f);
                rowRect.sizeDelta = new Vector2(620f, 59f);
                rowRect.anchoredPosition = new Vector2(0f, 310f);
            }

            var nameLabel = row.Find("Name");
            if (nameLabel != null)
            {
                var t = nameLabel.GetComponent<Text>();
                if (t != null)
                    t.text = "昵称";
            }

            for (var i = row.childCount - 1; i >= 0; i--)
            {
                var child = row.GetChild(i);
                if (child.name == "Name")
                    continue;
                Object.DestroyImmediate(child.gameObject);
            }

            var inputBg = MakeImage("InputBg", rowRect, Grey, true);
            inputBg.type = Image.Type.Sliced;
            var inputRect = inputBg.rectTransform;
            inputRect.anchorMin = new Vector2(1f, 0.5f);
            inputRect.anchorMax = new Vector2(1f, 0.5f);
            inputRect.pivot = new Vector2(1f, 0.5f);
            inputRect.sizeDelta = new Vector2(320f, 52f);
            inputRect.anchoredPosition = new Vector2(-24f, 0f);

            var placeholder = Label(inputRect, "Placeholder", "未设置", 22, UIStyle.TextMuted,
                Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f),
                Vector2.zero, Vector2.zero, TextAnchor.MiddleLeft);
            var ph = placeholder.rectTransform;
            ph.offsetMin = new Vector2(16f, 0f);
            ph.offsetMax = new Vector2(-16f, 0f);

            var value = Label(inputRect, "Text", "", 22, UIStyle.TextMain,
                Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f),
                Vector2.zero, Vector2.zero, TextAnchor.MiddleLeft);
            var vr = value.rectTransform;
            vr.offsetMin = new Vector2(16f, 0f);
            vr.offsetMax = new Vector2(-16f, 0f);

            var input = inputBg.gameObject.AddComponent<InputField>();
            input.textComponent = value;
            input.placeholder = placeholder;
            input.characterLimit = PlayerNickname.MaxLength;
            panel.NicknameInput = input;
            panel.NicknameValue = value;

            EditorUtility.SetDirty(root);
            PrefabUtility.SaveAsPrefabAsset(root, SettingsPath);
            PrefabUtility.UnloadPrefabContents(root);
            return true;
        }

        static void EnsureSprite(string path)
        {
            if (!File.Exists(path))
                return;
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null)
                return;
            if (importer.textureType != TextureImporterType.Sprite)
            {
                importer.textureType = TextureImporterType.Sprite;
                importer.spritePixelsPerUnit = 100f;
                importer.mipmapEnabled = false;
                importer.SaveAndReimport();
            }
        }

        static Image MakeImage(string name, Transform parent, string spritePath, bool raycast)
        {
            var rect = UIViewFactory.CreateRect(name, parent);
            var image = rect.gameObject.AddComponent<Image>();
            image.sprite = string.IsNullOrEmpty(spritePath) ? UIStyle.WhiteSprite : LoadSprite(spritePath);
            image.color = Color.white;
            image.raycastTarget = raycast;
            return image;
        }

        static Sprite LoadSprite(string path)
        {
            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            if (sprite != null)
                return sprite;
            return UIStyle.WhiteSprite;
        }

        static Text Label(
            RectTransform parent,
            string name,
            string content,
            int size,
            Color color,
            Vector2 anchorMin,
            Vector2 anchorMax,
            Vector2 pivot,
            Vector2 sizeDelta,
            Vector2 anchoredPos,
            TextAnchor align)
        {
            var rect = UIViewFactory.CreateRect(name, parent);
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.pivot = pivot;
            rect.sizeDelta = sizeDelta;
            rect.anchoredPosition = anchoredPos;
            var text = rect.gameObject.AddComponent<Text>();
            UIStyle.ApplyTextStyle(text);
            text.text = content;
            text.fontSize = size;
            text.color = color;
            text.alignment = align;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Truncate;
            text.raycastTarget = false;
            return text;
        }

        static void MarkAddressable(string path, string address)
        {
            var settings = AddressableAssetSettingsDefaultObject.GetSettings(false);
            if (settings == null)
                return;
            var group = settings.FindGroup("core_ui");
            if (group == null)
                return;
            var guid = AssetDatabase.AssetPathToGUID(path);
            if (string.IsNullOrEmpty(guid))
                return;
            var entry = settings.CreateOrMoveEntry(guid, group, false, false);
            if (entry == null)
                return;
            entry.address = address;
            entry.SetLabel(AssetLabels.Core, true, true);
            settings.SetDirty(AddressableAssetSettings.ModificationEvent.EntryMoved, entry, true);
        }
    }
}
