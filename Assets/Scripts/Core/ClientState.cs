using System;
using System.Collections.Generic;

namespace DarkOsechi.Core
{
    /// <summary>
    /// クライアント側が受け取った最新状態。UI はこれを読むだけにする。
    /// ホストも自分宛てのメッセージをここで受け取る（ホスト＝サーバー兼クライアント）。
    /// </summary>
    public sealed class ClientState
    {
        public const int MaxNotices = 20;

        public LobbyState Lobby { get; private set; }
        public PlayerView View { get; private set; }
        public IReadOnlyList<string> Notices => _notices;

        private readonly List<string> _notices = new List<string>();

        public event Action LobbyChanged;
        public event Action ViewChanged;
        public event Action<string> NoticeReceived;

        public void HandleMessage(string messageName, byte[] payload)
        {
            switch (messageName)
            {
                case Protocol.MsgLobby:
                    if (LobbyState.TryDeserialize(payload, out var lobby))
                    {
                        Lobby = lobby;
                        if (!lobby.GameInProgress) View = null;
                        LobbyChanged?.Invoke();
                    }
                    break;
                case Protocol.MsgView:
                    if (PlayerView.TryDeserialize(payload, out var view))
                    {
                        View = view;
                        ViewChanged?.Invoke();
                    }
                    break;
                case Protocol.MsgNotice:
                    if (Notice.TryDeserialize(payload, out var text)) AddNotice(text);
                    break;
            }
        }

        public void AddNotice(string text)
        {
            _notices.Add(text);
            if (_notices.Count > MaxNotices) _notices.RemoveAt(0);
            NoticeReceived?.Invoke(text);
        }

        public void Clear()
        {
            Lobby = null;
            View = null;
            _notices.Clear();
        }
    }
}
