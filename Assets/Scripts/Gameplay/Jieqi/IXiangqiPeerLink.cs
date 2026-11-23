using System;

namespace SmallGames
{
    /// <summary>局域网或公网联机的对端连接。主线程用 <see cref="TryTake"/> 取消息。</summary>
    public interface IXiangqiPeerLink : IDisposable
    {
        bool Ready { get; }

        bool Failed { get; }

        string FailMessage { get; }

        /// <summary>对局中对方主动离开或心跳超时。为 true 时应判本方获胜。</summary>
        bool PeerAbandoned { get; }

        /// <summary>揭棋发牌种子；技能象棋可忽略。</summary>
        int DealSeed { get; }

        /// <summary>是否房主（执红）。公网匹配成功后才有意义。</summary>
        bool IsHost { get; }

        bool TryTake(out byte kind, out int fromX, out int fromY, out int toX, out int toY, out int ply);

        void SendMove(int fromX, int fromY, int toX, int toY, int ply);

        void SendDrawAsk();

        void SendDrawAnswer(bool agree);

        void SendResign();
    }
}
