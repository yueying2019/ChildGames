using UnityEngine;
using UnityEngine.UI;

namespace SmallGames
{
    /// <summary>联机前填写昵称。确认后写入设置并进入联机关卡。</summary>
    public class XiangqiNicknamePanel : UIPanel
    {
        public Button DimButton;
        public Button CloseButton;
        public Button ConfirmButton;
        public InputField NicknameInput;
        public Text TitleText;
        public Text HintText;

        GameModeType _mode;
        int _levelIndex;

        public override void BindListeners()
        {
            base.BindListeners();
            Wire(DimButton, CloseSelf);
            Wire(CloseButton, CloseSelf);
            Wire(ConfirmButton, Confirm);
        }

        public override void OnOpen(object payload)
        {
            base.OnOpen(payload);
            _mode = GameModeType.Jieqi;
            _levelIndex = JieqiSession.JieqiOnlineLevelIndex;
            if (payload is XiangqiNicknamePayload data)
            {
                _mode = data.Mode;
                _levelIndex = data.LevelIndex;
            }

            if (TitleText != null)
                TitleText.text = "设置昵称";
            if (HintText != null)
                HintText.text = "联机需要昵称，最多" + PlayerNickname.MaxLength + "个字";
            if (NicknameInput != null)
            {
                NicknameInput.characterLimit = PlayerNickname.MaxLength;
                NicknameInput.text = PlayerNickname.Current;
                NicknameInput.ActivateInputField();
            }
        }

        void CloseSelf()
        {
            UIManager.Instance.Close(UIPanelId.XiangqiNickname);
        }

        void Confirm()
        {
            var raw = NicknameInput != null ? NicknameInput.text : string.Empty;
            var name = PlayerNickname.Sanitize(raw);
            if (string.IsNullOrEmpty(name))
            {
                UIManager.Instance?.ShowToast("请输入昵称");
                return;
            }

            PlayerNickname.Set(name);
            CloseSelf();
            GameManager.Instance?.StartGame(_mode, _levelIndex);
        }
    }

    public sealed class XiangqiNicknamePayload
    {
        public GameModeType Mode;
        public int LevelIndex;
    }
}
