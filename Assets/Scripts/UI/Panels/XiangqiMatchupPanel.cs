using System.Collections;
using UnityEngine;
using UnityEngine.UI;

namespace SmallGames
{
    /// <summary>联机匹配成功后的对战信息：昵称飞入 + VS + 火焰，约 2 秒后关闭。</summary>
    public class XiangqiMatchupPanel : UIPanel
    {
        public const float ShowSeconds = 2f;
        const string VsAddress = "UI/xiangqi_vs";
        const string FlameAddress = "UI/xiangqi_flame";

        public CanvasGroup RootGroup;
        public RectTransform LocalNameRoot;
        public RectTransform PeerNameRoot;
        public Text LocalNameText;
        public Text PeerNameText;
        public RectTransform VsRoot;
        public Image VsImage;
        public RectTransform[] FlameRoots;
        /// <summary>打包依赖：预制体直接引用，避免仅靠运行时 Address 加载失败成白块。</summary>
        public Sprite VsSprite;
        public Sprite FlameSprite;

        Coroutine _play;
        bool _built;
        Vector2 _localRest;
        Vector2 _peerRest;
        Vector2[] _flameRest;

        public override void OnOpen(object payload)
        {
            base.OnOpen(payload);
            EnsureBuilt();
            var local = "我";
            var peer = "对手";
            if (payload is XiangqiMatchupPayload data)
            {
                local = PlayerNickname.DisplayOrDefault(data.LocalName, "我");
                peer = PlayerNickname.DisplayOrDefault(data.PeerName, "对手");
            }

            if (LocalNameText != null)
                LocalNameText.text = local;
            if (PeerNameText != null)
                PeerNameText.text = peer;

            if (_play != null)
                StopCoroutine(_play);
            _play = StartCoroutine(PlayRoutine());
        }

        /// <summary>昵称与火焰围绕 VS；透明 PNG；字号加大。</summary>
        void EnsureBuilt()
        {
            if (TryReusePrefabLayout())
            {
                BindSprites();
                _built = true;
                return;
            }

            var root = transform as RectTransform;
            if (root == null)
                return;

            for (var i = root.childCount - 1; i >= 0; i--)
                Destroy(root.GetChild(i).gameObject);

            if (RootGroup == null)
                RootGroup = gameObject.GetComponent<CanvasGroup>() ?? gameObject.AddComponent<CanvasGroup>();

            var dim = UIViewFactory.CreateImage("Dim", root, new Color(0f, 0f, 0f, 0.55f));
            dim.raycastTarget = true;

            VsRoot = UIViewFactory.CreateRect("Vs", root);
            VsRoot.anchorMin = new Vector2(0.5f, 0.5f);
            VsRoot.anchorMax = new Vector2(0.5f, 0.5f);
            VsRoot.pivot = new Vector2(0.5f, 0.5f);
            VsRoot.sizeDelta = new Vector2(440f, 440f);
            VsRoot.anchoredPosition = Vector2.zero;
            VsImage = UIViewFactory.CreateImage("VsImage", VsRoot, Color.white);
            VsImage.raycastTarget = false;
            VsImage.preserveAspect = true;

            LocalNameRoot = UIViewFactory.CreateRect("LocalName", root);
            LocalNameRoot.anchorMin = new Vector2(0.5f, 0.5f);
            LocalNameRoot.anchorMax = new Vector2(0.5f, 0.5f);
            LocalNameRoot.pivot = new Vector2(1f, 0.5f);
            LocalNameRoot.sizeDelta = new Vector2(380f, 120f);
            LocalNameText = UIViewFactory.CreateText("Text", LocalNameRoot, "我", 78, UIStyle.Accent, TextAnchor.MiddleRight);
            LocalNameText.fontStyle = FontStyle.Bold;
            LocalNameText.rectTransform.offsetMin = Vector2.zero;
            LocalNameText.rectTransform.offsetMax = Vector2.zero;

            PeerNameRoot = UIViewFactory.CreateRect("PeerName", root);
            PeerNameRoot.anchorMin = new Vector2(0.5f, 0.5f);
            PeerNameRoot.anchorMax = new Vector2(0.5f, 0.5f);
            PeerNameRoot.pivot = new Vector2(0f, 0.5f);
            PeerNameRoot.sizeDelta = new Vector2(380f, 120f);
            PeerNameText = UIViewFactory.CreateText("Text", PeerNameRoot, "对手", 78, UIStyle.AccentGreen, TextAnchor.MiddleLeft);
            PeerNameText.fontStyle = FontStyle.Bold;
            PeerNameText.rectTransform.offsetMin = Vector2.zero;
            PeerNameText.rectTransform.offsetMax = Vector2.zero;

            // 围绕 VS 的火焰簇（左上昵称侧 + 右下昵称侧）
            var spots = new Vector2[]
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
            FlameRoots = new RectTransform[spots.Length];
            for (var i = 0; i < spots.Length; i++)
            {
                var flameRoot = UIViewFactory.CreateRect("Flame" + i, root);
                flameRoot.anchorMin = new Vector2(0.5f, 0.5f);
                flameRoot.anchorMax = new Vector2(0.5f, 0.5f);
                flameRoot.pivot = new Vector2(0.5f, 0.2f);
                var scale = i % 3 == 0 ? 1.15f : (i % 3 == 1 ? 0.9f : 1f);
                flameRoot.sizeDelta = new Vector2(100f * scale, 140f * scale);
                flameRoot.anchoredPosition = spots[i];
                var flame = UIViewFactory.CreateImage("Img", flameRoot, Color.white);
                flame.raycastTarget = false;
                flame.preserveAspect = true;
                FlameRoots[i] = flameRoot;
            }

            _localRest = new Vector2(-200f, 155f);
            _peerRest = new Vector2(200f, -155f);
            _flameRest = spots;
            ApplyRestLayout();
            BindSprites();
            _built = true;
        }

        bool TryReusePrefabLayout()
        {
            if (LocalNameRoot == null || PeerNameRoot == null || VsRoot == null)
                return false;
            if (FlameRoots == null || FlameRoots.Length < 8)
                return false;

            // 旧预制体把昵称锚在角落，强制改到 VS 旁。
            LocalNameRoot.anchorMin = new Vector2(0.5f, 0.5f);
            LocalNameRoot.anchorMax = new Vector2(0.5f, 0.5f);
            LocalNameRoot.pivot = new Vector2(1f, 0.5f);
            LocalNameRoot.sizeDelta = new Vector2(380f, 120f);
            PeerNameRoot.anchorMin = new Vector2(0.5f, 0.5f);
            PeerNameRoot.anchorMax = new Vector2(0.5f, 0.5f);
            PeerNameRoot.pivot = new Vector2(0f, 0.5f);
            PeerNameRoot.sizeDelta = new Vector2(380f, 120f);
            VsRoot.anchorMin = new Vector2(0.5f, 0.5f);
            VsRoot.anchorMax = new Vector2(0.5f, 0.5f);
            VsRoot.anchoredPosition = Vector2.zero;
            VsRoot.sizeDelta = new Vector2(440f, 440f);

            _localRest = new Vector2(-200f, 155f);
            _peerRest = new Vector2(200f, -155f);
            _flameRest = new Vector2[FlameRoots.Length];
            for (var i = 0; i < FlameRoots.Length; i++)
            {
                if (FlameRoots[i] == null)
                    continue;
                FlameRoots[i].anchorMin = new Vector2(0.5f, 0.5f);
                FlameRoots[i].anchorMax = new Vector2(0.5f, 0.5f);
                _flameRest[i] = FlameRoots[i].anchoredPosition;
            }

            if (LocalNameText != null)
            {
                LocalNameText.fontSize = 78;
                LocalNameText.fontStyle = FontStyle.Bold;
                LocalNameText.alignment = TextAnchor.MiddleRight;
            }

            if (PeerNameText != null)
            {
                PeerNameText.fontSize = 78;
                PeerNameText.fontStyle = FontStyle.Bold;
                PeerNameText.alignment = TextAnchor.MiddleLeft;
            }

            ApplyRestLayout();
            return true;
        }

        void ApplyRestLayout()
        {
            if (LocalNameRoot != null)
                LocalNameRoot.anchoredPosition = _localRest;
            if (PeerNameRoot != null)
                PeerNameRoot.anchoredPosition = _peerRest;
            if (FlameRoots == null || _flameRest == null)
                return;
            for (var i = 0; i < FlameRoots.Length && i < _flameRest.Length; i++)
            {
                if (FlameRoots[i] != null)
                    FlameRoots[i].anchoredPosition = _flameRest[i];
            }
        }

        void BindSprites()
        {
            if (VsSprite == null)
                VsSprite = AssetHub.Load<Sprite>(VsAddress);
            if (FlameSprite == null)
                FlameSprite = AssetHub.Load<Sprite>(FlameAddress);

            if (VsImage != null && VsSprite != null)
                VsImage.sprite = VsSprite;

            if (FlameSprite == null || FlameRoots == null)
                return;
            for (var i = 0; i < FlameRoots.Length; i++)
            {
                if (FlameRoots[i] == null)
                    continue;
                var image = FlameRoots[i].GetComponentInChildren<Image>(true);
                if (image != null)
                    image.sprite = FlameSprite;
            }
        }

        public override void OnClose()
        {
            if (_play != null)
            {
                StopCoroutine(_play);
                _play = null;
            }

            KillAnims();
            base.OnClose();
        }

        IEnumerator PlayRoutine()
        {
            PreparePose();
            if (RootGroup != null)
            {
                RootGroup.alpha = 1f;
                RootGroup.blocksRaycasts = true;
                RootGroup.interactable = false;
            }

            if (LocalNameRoot != null)
            {
                var to = _localRest;
                var from = to + new Vector2(-360f, 80f);
                LocalNameRoot.anchoredPosition = from;
                UITween.Move(LocalNameRoot, from, to, 0.35f, EaseKind.OutCubic).SetUnscaled(true);
            }

            if (PeerNameRoot != null)
            {
                var to = _peerRest;
                var from = to + new Vector2(360f, -80f);
                PeerNameRoot.anchoredPosition = from;
                UITween.Move(PeerNameRoot, from, to, 0.35f, EaseKind.OutCubic).SetUnscaled(true);
            }

            if (VsRoot != null)
            {
                VsRoot.localScale = Vector3.one * 0.2f;
                UITween.Scale(VsRoot, 0.2f, 1.08f, 0.28f, EaseKind.OutBack).SetUnscaled(true);
            }

            PlayFlames();
            yield return new WaitForSecondsRealtime(ShowSeconds);
            _play = null;
            if (IsOpen)
                UIManager.Instance?.Close(UIPanelId.XiangqiMatchup);
        }

        void PreparePose()
        {
            KillAnims();
            if (LocalNameRoot != null)
                LocalNameRoot.localScale = Vector3.one;
            if (PeerNameRoot != null)
                PeerNameRoot.localScale = Vector3.one;
            if (VsRoot != null)
                VsRoot.localScale = Vector3.one;
            if (FlameRoots == null)
                return;
            for (var i = 0; i < FlameRoots.Length; i++)
            {
                var flame = FlameRoots[i];
                if (flame == null)
                    continue;
                flame.gameObject.SetActive(true);
                flame.localScale = Vector3.one * 0.35f;
                if (_flameRest != null && i < _flameRest.Length)
                    flame.anchoredPosition = _flameRest[i];
                var image = flame.GetComponentInChildren<Image>(true);
                if (image != null)
                {
                    var c = image.color;
                    c.a = 0f;
                    image.color = c;
                }
            }
        }

        void PlayFlames()
        {
            if (FlameRoots == null)
                return;
            for (var i = 0; i < FlameRoots.Length; i++)
            {
                var flame = FlameRoots[i];
                if (flame == null)
                    continue;
                var image = flame.GetComponentInChildren<Image>(true);
                var start = _flameRest != null && i < _flameRest.Length ? _flameRest[i] : flame.anchoredPosition;
                var end = start + new Vector2((i % 2 == 0 ? -1f : 1f) * 14f, 80f + (i % 3) * 12f);
                var peak = 0.75f + (i % 4) * 0.06f;
                UITween.Scale(flame, 0.35f, peak, 0.4f, EaseKind.OutCubic).SetUnscaled(true);
                UITween.Move(flame, start, end, 0.9f, EaseKind.OutCubic).SetUnscaled(true);
                if (image == null)
                    continue;
                UITween.Custom(image, 0.9f, u =>
                {
                    var c = image.color;
                    c.a = u < 0.18f ? u / 0.18f : 1f - (u - 0.18f) / 0.82f;
                    image.color = c;
                }, EaseKind.Linear).SetUnscaled(true);
            }
        }

        void KillAnims()
        {
            if (LocalNameRoot != null)
                UITween.KillTarget(LocalNameRoot);
            if (PeerNameRoot != null)
                UITween.KillTarget(PeerNameRoot);
            if (VsRoot != null)
                UITween.KillTarget(VsRoot);
            if (FlameRoots == null)
                return;
            for (var i = 0; i < FlameRoots.Length; i++)
            {
                if (FlameRoots[i] == null)
                    continue;
                UITween.KillTarget(FlameRoots[i]);
                var image = FlameRoots[i].GetComponentInChildren<Image>(true);
                if (image != null)
                    UITween.KillTarget(image);
            }
        }
    }

    public sealed class XiangqiMatchupPayload
    {
        public string LocalName;
        public string PeerName;
    }
}
