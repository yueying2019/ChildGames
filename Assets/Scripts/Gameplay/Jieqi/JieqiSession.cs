using System.Collections;
using UnityEngine;

namespace SmallGames
{
    /// <summary>
    /// 新规揭棋对局。LevelIndex 0 是双人，1 是玩家执红对电脑，2 起是残局。
    /// <see cref="EditorLevelIndex"/> 是残局编辑，不进残局目录。
    /// </summary>
    public class JieqiSession : GameSessionBase
    {
        public const int EditorLevelIndex = 1000;
        public const int SkillLanHostLevelIndex = 2100;
        public const int SkillLanGuestLevelIndex = 2101;
        public const int JieqiLanHostLevelIndex = 2200;
        public const int JieqiLanGuestLevelIndex = 2201;
        public const int SkillOnlineLevelIndex = 2110;
        public const int JieqiOnlineLevelIndex = 2210;

        public override GameModeType Mode => SkillMatch ? GameModeType.SkillXiangqi : GameModeType.Jieqi;

        protected virtual bool SkillMatch => false;

        public override bool HasNextLevel =>
            JieqiEndgameCatalog.IsLevelIndex(LevelIndex) &&
            JieqiEndgameCatalog.IndexFromLevel(LevelIndex) + 1 < JieqiEndgameCatalog.Count;

        JieqiMatch _match;
        JieqiGameView _view;
        string _puzzleTitle;
        const float EndRevealSeconds = 2f;

        bool _finished;
        bool _editor;
        enum LanPrompt
        {
            None,
            ConfirmDraw,
            ConfirmResign,
            WaitDraw,
            AnswerDraw
        }

        bool _lan;
        bool _online;
        bool _lanHost;
        bool _lanReady;
        bool _lanBoardReady;
        string _lanFail;
        string _guestIp;
        int _lanSeed;
        IXiangqiPeerLink _link;
        LanPrompt _ask;
        Coroutine _endReveal;
        Coroutine _matchup;

        public static bool IsSkillLanIndex(int levelIndex)
        {
            return levelIndex == SkillLanHostLevelIndex || levelIndex == SkillLanGuestLevelIndex;
        }

        public static bool IsJieqiLanIndex(int levelIndex)
        {
            return levelIndex == JieqiLanHostLevelIndex || levelIndex == JieqiLanGuestLevelIndex;
        }

        public static bool IsLanIndex(int levelIndex)
        {
            return IsSkillLanIndex(levelIndex) || IsJieqiLanIndex(levelIndex);
        }

        public static bool IsOnlineIndex(int levelIndex)
        {
            return levelIndex == SkillOnlineLevelIndex || levelIndex == JieqiOnlineLevelIndex;
        }

        /// <summary>局域网或公网联机，都不扣体力。</summary>
        public static bool IsNetIndex(int levelIndex)
        {
            return IsLanIndex(levelIndex) || IsOnlineIndex(levelIndex);
        }

        public static bool IsEditorIndex(int levelIndex)
        {
            return levelIndex == EditorLevelIndex;
        }

        protected override void OnStart()
        {
            AudioManager.Instance?.HoldBgm();
            _finished = false;
            _editor = false;
            _lan = false;
            _online = false;
            _lanHost = false;
            _lanReady = false;
            _lanBoardReady = false;
            _lanFail = null;
            _lanSeed = 1;
            _ask = LanPrompt.None;
            _match = new JieqiMatch();
            _puzzleTitle = null;
            if (SkillMatch && IsEditorIndex(LevelIndex))
            {
                _editor = true;
                _match.Engine.DealSkill();
                _match.StartOnCurrent(
                    JieqiPlayMode.TwoPlayer,
                    JieqiCamp.Red,
                    Random.Range(1, int.MaxValue));
                _lanBoardReady = true;
            }
            else if (SkillMatch && IsOnlineIndex(LevelIndex))
            {
                // 公网匹配后再按角色摆盘。
                _lan = true;
                _online = true;
            }
            else if (SkillMatch && IsSkillLanIndex(LevelIndex))
            {
                _lan = true;
                _lanHost = LevelIndex == SkillLanHostLevelIndex;
                _match.Engine.DealSkill();
                _match.StartOnCurrent(
                    JieqiPlayMode.Lan,
                    _lanHost ? JieqiCamp.Red : JieqiCamp.Black,
                    1);
                _lanBoardReady = true;
            }
            else if (SkillMatch)
            {
                _match.Engine.DealSkill();
                var versusAi = LevelIndex == 1;
                _match.StartOnCurrent(
                    versusAi ? JieqiPlayMode.VersusAi : JieqiPlayMode.TwoPlayer,
                    JieqiCamp.Red,
                    Random.Range(1, int.MaxValue));
                _lanBoardReady = true;
            }
            else if (IsOnlineIndex(LevelIndex))
            {
                _lan = true;
                _online = true;
            }
            else if (IsJieqiLanIndex(LevelIndex))
            {
                // 揭棋局域网：房主先发牌；加入方等 Hello 里的种子再 Deal，保证暗子一致。
                _lan = true;
                _lanHost = LevelIndex == JieqiLanHostLevelIndex;
                if (_lanHost)
                {
                    _lanSeed = Random.Range(1, int.MaxValue);
                    _match.Start(JieqiPlayMode.Lan, _lanSeed, JieqiCamp.Red);
                    _lanBoardReady = true;
                }
            }
            else if (JieqiEndgameCatalog.IsLevelIndex(LevelIndex))
            {
                var index = JieqiEndgameCatalog.IndexFromLevel(LevelIndex);
                _puzzleTitle = JieqiEndgameCatalog.Title(index);
                JieqiEndgameCatalog.Load(_match.Engine, index);
                _match.StartOnCurrent(JieqiPlayMode.VersusAi, JieqiCamp.Red, Random.Range(1, int.MaxValue));
                _lanBoardReady = true;
            }
            else if (IsEditorIndex(LevelIndex))
            {
                _editor = true;
                _match.Start(
                    JieqiPlayMode.TwoPlayer,
                    Random.Range(1, int.MaxValue),
                    JieqiCamp.Red);
                _lanBoardReady = true;
            }
            else
            {
                var versusAi = LevelIndex == 1;
                _match.Start(
                    versusAi ? JieqiPlayMode.VersusAi : JieqiPlayMode.TwoPlayer,
                    Random.Range(1, int.MaxValue),
                    JieqiCamp.Red);
                _lanBoardReady = true;
            }

            _view = UiPrefabs.Instantiate<JieqiGameView>(UiPrefabs.JieqiView, Root);
            if (_view == null)
                return;

            _view.Changed += OnChanged;
            _view.HintClicked += OnHintClicked;
            if (_lanBoardReady)
                _view.Play(_match);
            if (_editor)
                _view.BeginEditor(SkillMatch);
            _view.SetHintVisible(!_editor);
            _view.SetLanActions(false);
            if (_lan)
            {
                _view.LocalMove += OnLocalMove;
                _view.LanDrawClicked += OnLanDraw;
                _view.LanResignClicked += OnLanResign;
                _view.SetLocked(true);
                if (_online)
                {
                    BeginOnline();
                }
                else
                {
                    _view.SetSeat(_lanHost ? JieqiCamp.Red : JieqiCamp.Black);
                    BeginLan();
                }
            }
            else
            {
                _view.SetLocked(IsPaused);
            }

            Sync();
        }

        void Update()
        {
            if (!_lan || _link == null || _lanFail != null)
                return;
            if (!_lanReady)
            {
                if (_link.Failed)
                {
                    FailLan();
                    return;
                }

                if (!_link.Ready)
                    return;
                if (!EnsureLanBoard())
                {
                    FailLan("开局对不上");
                    return;
                }

                _lanReady = true;
                if (_online)
                {
                    if (_view != null)
                        _view.SetLanActions(false);
                    LockBoard();
                    Sync();
                    BeginOnlineMatchup();
                }
                else
                {
                    if (_view != null)
                        _view.SetLanActions(!_finished);
                    LockBoard();
                    Sync();
                }
            }

            while (_link.TryTake(out var kind, out var fromX, out var fromY, out var toX, out var toY, out var ply))
            {
                if (_finished)
                    continue;
                if (kind == XiangqiLanLink.InboxMove)
                {
                    if (_match == null || ply != _match.PlyCount + 1 || !_match.PlayRemote(fromX, fromY, toX, toY, out var step))
                    {
                        FailLan("着法对不上");
                        return;
                    }

                    _view.PlayIncoming(step);
                    continue;
                }

                ApplyLanNotice(kind);
            }

            if (_link.Failed && !_finished)
                HandleLinkFailed();
        }

        /// <summary>对局已开始且对方离开/掉线：判本方胜；否则只提示断线。</summary>
        void HandleLinkFailed()
        {
            if (_lanReady
                && _link != null
                && _link.PeerAbandoned
                && _match != null
                && _match.Engine.Outcome == JieqiOutcome.Playing)
            {
                WinByOpponentLeft();
                return;
            }

            FailLan();
        }

        void WinByOpponentLeft()
        {
            if (_finished || _match == null)
                return;
            UIManager.Instance?.ShowToast("对方离开，你获胜");
            var winner = _match.HumanCamp == JieqiCamp.Red
                ? JieqiOutcome.RedWin
                : JieqiOutcome.BlackWin;
            FinishAgreed(winner);
        }

        void BeginOnlineMatchup()
        {
            if (_matchup != null)
                return;
            _matchup = StartCoroutine(ShowOnlineMatchup());
        }

        IEnumerator ShowOnlineMatchup()
        {
            var local = PlayerNickname.Current;
            var peer = "对手";
            if (_link is XiangqiOnlineLink online)
                peer = PlayerNickname.DisplayOrDefault(online.PeerName, "对手");
            UIManager.Instance?.Open(UIPanelId.XiangqiMatchup, new XiangqiMatchupPayload
            {
                LocalName = local,
                PeerName = peer
            });
            yield return new WaitForSecondsRealtime(XiangqiMatchupPanel.ShowSeconds + 0.05f);
            _matchup = null;
            if (UIManager.Instance != null && UIManager.Instance.IsOpen(UIPanelId.XiangqiMatchup))
                UIManager.Instance.Close(UIPanelId.XiangqiMatchup);
            if (_finished || _view == null)
                yield break;
            _view.SetLanActions(true);
            LockBoard();
            Sync();
        }

        void BeginLan()
        {
            var link = new XiangqiLanLink();
            _link = link;
            var kind = SkillMatch ? XiangqiLanKind.Skill : XiangqiLanKind.Jieqi;
            if (!_lanHost && string.IsNullOrEmpty(_guestIp))
                _guestIp = XiangqiLanBrowser.TakeJoin(kind);
            var ok = _lanHost
                ? link.StartHost(kind, _lanSeed)
                : link.StartGuest(kind, _guestIp);
            if (ok)
                return;
            FailLan();
            _link.Dispose();
            _link = null;
        }

        void BeginOnline()
        {
            if (!XiangqiOnlineLink.CanUse())
            {
                FailLan("当前平台不能联网对战");
                return;
            }

            var link = new XiangqiOnlineLink();
            _link = link;
            var kind = SkillMatch ? XiangqiLanKind.Skill : XiangqiLanKind.Jieqi;
            _lanSeed = Random.Range(1, int.MaxValue);
            if (link.Start(kind, _lanSeed, PlayerNickname.Current))
                return;
            FailLan(link.FailMessage);
            _link.Dispose();
            _link = null;
        }

        /// <summary>揭棋加入方在拿到种子后才摆盘。公网匹配成功后按角色摆盘。</summary>
        bool EnsureLanBoard()
        {
            if (_lanBoardReady)
                return true;
            if (_link == null || _view == null || _match == null)
                return false;
            if (_online)
                return EnsureOnlineBoard();
            // 局域网房主开局已摆盘；加入方等种子。
            if (_lanHost)
                return false;
            var seed = _link.DealSeed;
            if (seed < 1)
                return false;
            _lanSeed = seed;
            _match.Start(JieqiPlayMode.Lan, seed, JieqiCamp.Black);
            _view.Play(_match);
            _lanBoardReady = true;
            return true;
        }

        bool EnsureOnlineBoard()
        {
            if (!_link.Ready)
                return false;
            _lanHost = _link.IsHost;
            if (SkillMatch)
            {
                _match.Engine.DealSkill();
                _match.StartOnCurrent(
                    JieqiPlayMode.Lan,
                    _lanHost ? JieqiCamp.Red : JieqiCamp.Black,
                    1);
            }
            else
            {
                var seed = _lanHost ? _lanSeed : _link.DealSeed;
                if (seed < 1)
                    return false;
                _lanSeed = seed;
                _match.Start(
                    JieqiPlayMode.Lan,
                    seed,
                    _lanHost ? JieqiCamp.Red : JieqiCamp.Black);
            }

            _view.SetSeat(_lanHost ? JieqiCamp.Red : JieqiCamp.Black);
            _view.Play(_match);
            _lanBoardReady = true;
            return true;
        }

        void OnLocalMove(JieqiStep step)
        {
            if (!_lanReady || _link == null || _match == null)
                return;
            _link.SendMove(step.Move.FromX, step.Move.FromY, step.Move.ToX, step.Move.ToY, _match.PlyCount);
        }

        void FailLan(string message = null)
        {
            if (_finished || _lanFail != null)
                return;
            if (!string.IsNullOrEmpty(message))
                _lanFail = message;
            else if (_link != null && !string.IsNullOrEmpty(_link.FailMessage))
                _lanFail = _link.FailMessage;
            else
                _lanFail = "连接断了";
            _lanReady = false;
            _ask = LanPrompt.None;
            UIManager.Instance?.ShowToast(_lanFail);
            if (_view != null)
            {
                _view.HideLanAsk();
                _view.SetLanActions(false);
                _view.SetLocked(true);
            }

            Sync();
        }

        void OnLanDraw()
        {
            if (!CanLanAct())
            {
                if (_ask == LanPrompt.WaitDraw)
                    UIManager.Instance?.ShowToast("请等对方回应");
                return;
            }

            _ask = LanPrompt.ConfirmDraw;
            LockBoard();
            _view.ShowLanAsk("请求和棋", "向对方求和？", "确定", "取消", ConfirmDraw, CancelAsk);
        }

        void OnLanResign()
        {
            if (!CanLanAct())
            {
                if (_ask == LanPrompt.WaitDraw)
                    UIManager.Instance?.ShowToast("请等对方回应");
                return;
            }

            _ask = LanPrompt.ConfirmResign;
            LockBoard();
            _view.ShowLanAsk("认输", "认输后本局失败，确定吗？", "确定", "取消", ConfirmResign, CancelAsk);
        }

        bool CanLanAct()
        {
            return _lan && _lanReady && !_finished && _lanFail == null && _ask == LanPrompt.None
                && _link != null && _match != null && _view != null && !IsPaused
                && _match.Engine.Outcome == JieqiOutcome.Playing;
        }

        void ConfirmDraw()
        {
            if (_ask != LanPrompt.ConfirmDraw || _link == null || _finished)
                return;
            _link.SendDrawAsk();
            _ask = LanPrompt.WaitDraw;
            LockBoard();
            Sync();
        }

        void ConfirmResign()
        {
            if (_ask != LanPrompt.ConfirmResign || _link == null || _finished)
                return;
            _link.SendResign();
            var winner = _match != null && _match.HumanCamp == JieqiCamp.Red
                ? JieqiOutcome.BlackWin
                : JieqiOutcome.RedWin;
            FinishAgreed(winner);
        }

        void CancelAsk()
        {
            if (_ask != LanPrompt.ConfirmDraw && _ask != LanPrompt.ConfirmResign)
                return;
            _ask = LanPrompt.None;
            LockBoard();
        }

        void AcceptDraw()
        {
            if (_ask != LanPrompt.AnswerDraw || _link == null || _finished)
                return;
            _link.SendDrawAnswer(true);
            FinishAgreed(JieqiOutcome.Draw);
        }

        void RefuseDraw()
        {
            if (_ask != LanPrompt.AnswerDraw || _link == null || _finished)
                return;
            _link.SendDrawAnswer(false);
            _ask = LanPrompt.None;
            LockBoard();
            Sync();
        }

        void ApplyLanNotice(byte kind)
        {
            if (_finished || _match == null || _view == null)
                return;
            if (kind == XiangqiLanLink.InboxResign)
            {
                var winner = _match.HumanCamp == JieqiCamp.Red
                    ? JieqiOutcome.RedWin
                    : JieqiOutcome.BlackWin;
                FinishAgreed(winner);
                return;
            }

            if (kind == XiangqiLanLink.InboxDrawAsk)
            {
                if (_ask == LanPrompt.WaitDraw)
                {
                    FinishAgreed(JieqiOutcome.Draw);
                    return;
                }

                _ask = LanPrompt.AnswerDraw;
                LockBoard();
                _view.ShowLanAsk("和棋请求", "对方请求和棋，是否同意？", "同意", "拒绝", AcceptDraw, RefuseDraw);
                Sync();
                return;
            }

            if (kind == XiangqiLanLink.InboxDrawYes)
            {
                if (_ask != LanPrompt.WaitDraw)
                    return;
                FinishAgreed(JieqiOutcome.Draw);
                return;
            }

            if (kind == XiangqiLanLink.InboxDrawNo)
            {
                if (_ask != LanPrompt.WaitDraw)
                    return;
                _ask = LanPrompt.None;
                UIManager.Instance?.ShowToast("对方拒绝和棋");
                LockBoard();
                Sync();
            }
        }

        /// <summary>双方都已知道终局。先停输入，再走原来的揭子和结算。</summary>
        void FinishAgreed(JieqiOutcome outcome)
        {
            _ask = LanPrompt.None;
            if (_view != null)
            {
                _view.HideLanAsk();
                _view.SetHintVisible(false);
                _view.SetLanActions(false);
            }

            if (_match == null || _finished)
                return;
            _match.AgreeOutcome(outcome);
            OnChanged();
        }

        void LockBoard()
        {
            if (_view == null)
                return;
            _view.SetLocked(IsPaused || _finished || (_lan && !_lanReady) || _ask != LanPrompt.None);
        }

        protected override void OnRestart()
        {
            Unbind();
            base.OnRestart();
        }

        protected override void OnDispose()
        {
            Unbind();
            base.OnDispose();
        }

        protected override void OnPauseChanged(bool paused)
        {
            LockBoard();
        }

        void OnHintClicked()
        {
            ShowHint();
        }

        /// <summary>提示当前行棋方一步较有利的走法。结算等待和暂停时不标。</summary>
        public void ShowHint()
        {
            if (IsPaused || _view == null || _finished)
            {
                UIManager.Instance?.ShowToast("现在不能提示");
                return;
            }

            if (!_view.TryShowHint(out var message))
                UIManager.Instance?.ShowToast(string.IsNullOrEmpty(message) ? "现在不能提示" : message);
        }

        /// <summary>悔棋。对局已经结束时先收起结算，再把局面退回去。</summary>
        public void UndoMove()
        {
            if (IsPaused || _view == null)
                return;
            if (_lan)
            {
                UIManager.Instance?.ShowToast("联机不能悔棋");
                return;
            }

            var finished = _finished;
            CancelEndReveal();
            _finished = false;
            if (!_view.TryUndo())
            {
                _finished = finished;
                if (finished)
                    BeginEndReveal();
                UIManager.Instance?.ShowToast("还没有可悔的棋");
                return;
            }

            if (finished)
                UIManager.Instance?.Close(UIPanelId.Result);
        }

        public override void StartNextLevel()
        {
            if (!HasNextLevel)
                return;
            LevelIndex++;
            Restart();
        }

        protected override string GetStatusText()
        {
            if (_match == null)
                return "新规揭棋";
            if (_lanFail != null)
                return _lanFail;
            if (_lan && !_lanReady)
            {
                if (_online)
                    return _link != null && _link.IsHost ? "等待对手" : "正在匹配";
                return _lanHost ? "等待加入 " + XiangqiLanNet.LocalIp() : "正在连接";
            }
            var outcome = _match.Engine.Outcome;
            var head = string.IsNullOrEmpty(_puzzleTitle) ? null : _puzzleTitle;
            if (outcome == JieqiOutcome.Draw)
                return Join(head, "和棋");
            if (outcome == JieqiOutcome.RedWin)
                return Join(head, "红方胜");
            if (outcome == JieqiOutcome.BlackWin)
                return Join(head, "黑方胜");
            if (_ask == LanPrompt.WaitDraw)
                return Join(head, "等待对方回应和棋");
            if (_ask == LanPrompt.AnswerDraw)
                return Join(head, "对方请求和棋");
            if (_match.AiToMove)
                return Join(head, "电脑在想");
            return Join(head, _match.Engine.Turn == JieqiCamp.Red ? "红方走" : "黑方走");
        }

        void OnChanged()
        {
            Sync();
            if (_finished || _match == null)
                return;
            if (_editor && _view != null && _view.Editing)
                return;
            var outcome = _match.Engine.Outcome;
            if (outcome == JieqiOutcome.Playing)
                return;

            _finished = true;
            _ask = LanPrompt.None;
            if (_view != null)
            {
                _view.HideLanAsk();
                _view.SetHintVisible(false);
                _view.SetLanActions(false);
                _view.SetLocked(true);
                _view.ShowEndReveal();
            }

            BeginEndReveal();
        }

        /// <summary>终局先揭暗子。必须等 <see cref="EndRevealSeconds"/> 秒，结算才打开。</summary>
        void BeginEndReveal()
        {
            CancelEndReveal();
            _endReveal = StartCoroutine(OpenResultAfterReveal());
        }

        IEnumerator OpenResultAfterReveal()
        {
            yield return new WaitForSeconds(EndRevealSeconds);
            _endReveal = null;
            if (!_finished || _match == null)
                yield break;

            var outcome = _match.Engine.Outcome;
            var humanWon = _match.Mode == JieqiPlayMode.TwoPlayer
                ? outcome == JieqiOutcome.RedWin || outcome == JieqiOutcome.BlackWin
                : _match.HumanCamp == JieqiCamp.Red
                    ? outcome == JieqiOutcome.RedWin
                    : outcome == JieqiOutcome.BlackWin;
            // 揭棋的人机和残局赢了把体力补满。技能象棋、双人、和棋、输掉不算。
            var versusWin = humanWon && _match.Mode == JieqiPlayMode.VersusAi && !SkillMatch;
            var message = GetStatusText();
            if (versusWin)
            {
                FillEnergy();
                if (JieqiEndgameCatalog.IsLevelIndex(LevelIndex))
                    ProgressRepository.RecordJieqiEndgame(JieqiEndgameCatalog.IndexFromLevel(LevelIndex));
                var reward = "体力已回满（" + EnergyCatalog.Max + "/" + EnergyCatalog.Max + "）";
                message = string.IsNullOrEmpty(message) ? reward : message + "\n" + reward;
            }

            UIManager.Instance.Open(UIPanelId.Result, new ResultPayload
            {
                IsWin = humanWon,
                Mode = Mode,
                Message = message,
                HasNextLevel = HasNextLevel,
                Stars = humanWon ? StarCatalog.MaxStars : 0
            });
        }

        void Sync()
        {
            if (_view != null)
                _view.SetStatus(GetStatusText());
            RefreshHud();
        }

        /// <summary>人机或残局获胜后把体力补到上限。已经满了就只提示。</summary>
        static void FillEnergy()
        {
            var lack = EnergyCatalog.Max - EnergyRepository.Energy;
            if (lack > 0)
                EnergyRepository.Add(lack);
            UIManager.Instance?.ShowToast("体力已回满");
        }

        static string Join(string head, string body)
        {
            return string.IsNullOrEmpty(head) ? body : head + "  " + body;
        }

        void CancelEndReveal()
        {
            if (_endReveal == null)
                return;
            StopCoroutine(_endReveal);
            _endReveal = null;
        }

        void Unbind()
        {
            CancelEndReveal();
            if (_matchup != null)
            {
                StopCoroutine(_matchup);
                _matchup = null;
            }

            if (UIManager.Instance != null && UIManager.Instance.IsOpen(UIPanelId.XiangqiMatchup))
                UIManager.Instance.Close(UIPanelId.XiangqiMatchup);
            if (_link != null)
            {
                _link.Dispose();
                _link = null;
            }

            if (_view == null)
                return;
            _view.Changed -= OnChanged;
            _view.HintClicked -= OnHintClicked;
            _view.LocalMove -= OnLocalMove;
            _view.LanDrawClicked -= OnLanDraw;
            _view.LanResignClicked -= OnLanResign;
            _view = null;
        }
    }
}
