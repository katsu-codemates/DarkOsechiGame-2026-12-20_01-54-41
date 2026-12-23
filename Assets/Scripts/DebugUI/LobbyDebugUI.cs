using System.Collections.Generic;
using DarkOsechi.Network;
using UnityEngine;
using UnitySceneManager = UnityEngine.SceneManagement.SceneManager;

namespace DarkOsechi.DebugUI
{
    /// <summary>
    /// タイトルシーン上の仮ロビー画面（部屋を作る/入る、参加者一覧、開始）。
    /// タイトルの「スタート」ボタンから <see cref="Open"/> で開く。
    /// </summary>
    public sealed class LobbyDebugUI : MonoBehaviour
    {
        private static bool _requestedOpen;

        private enum Mode { Relay, Direct }

        private Mode _mode = Mode.Relay;
        private string _address = "127.0.0.1";
        private string _port = OsechiNetwork.DefaultPort.ToString();
        private string _joinCode = "";
        private bool _busy;
        private string _localError = "";
        private Vector2 _noticeScroll;
        private readonly List<Canvas> _hiddenCanvases = new List<Canvas>();

        /// <summary>タイトル画面からロビーを開く。</summary>
        public static void Open() => _requestedOpen = true;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => _requestedOpen = false;

        private void Start()
        {
            if (!RelaySessionConnector.IsAvailable) _mode = Mode.Direct;
        }

        private void OnEnable() => UnitySceneManager.sceneLoaded += OnSceneLoaded;
        private void OnDisable() => UnitySceneManager.sceneLoaded -= OnSceneLoaded;

        // シーンが切り替わると隠していた Canvas は破棄されるので、記録を捨てて新しいシーンで隠し直す
        private void OnSceneLoaded(UnityEngine.SceneManagement.Scene scene, UnityEngine.SceneManagement.LoadSceneMode mode) =>
            _hiddenCanvases.Clear();

        private static OsechiNetwork Net => OsechiNetwork.Instance;

        private bool ShouldShow
        {
            get
            {
                if (Net == null) return false;
                if (UnitySceneManager.GetActiveScene().name != OsechiNetwork.TitleSceneName) return false;
                return _requestedOpen || Net.Status != ConnectionStatus.Offline;
            }
        }

        private void Update()
        {
            bool show = ShouldShow;
            // IMGUI の下にあるタイトルのボタンが反応しないよう、表示中はシーンの Canvas を隠す
            if (show && _hiddenCanvases.Count == 0) HideSceneCanvases();
            else if (!show && _hiddenCanvases.Count > 0) RestoreSceneCanvases();
        }

        private void HideSceneCanvases()
        {
            foreach (var c in FindObjectsByType<Canvas>(FindObjectsSortMode.None))
            {
                if (c.enabled && c.isRootCanvas)
                {
                    c.enabled = false;
                    _hiddenCanvases.Add(c);
                }
            }
        }

        private void RestoreSceneCanvases()
        {
            foreach (var c in _hiddenCanvases) if (c != null) c.enabled = true;
            _hiddenCanvases.Clear();
        }

        private void OnGUI()
        {
            if (!ShouldShow) return;
            DebugGui.Begin();

            float w = 520f, h = 600f;
            var rect = new Rect((DebugGui.VirtualWidth - w) / 2f, (DebugGui.VirtualHeight - h) / 2f, w, h);
            GUILayout.BeginArea(rect, GUI.skin.box);
            GUILayout.Label("<b>闇おせち - マルチプレイ（仮UI）</b>", RichLabel(20));
            GUILayout.Space(8);

            switch (Net.Status)
            {
                case ConnectionStatus.Offline: DrawOffline(); break;
                case ConnectionStatus.Connecting: DrawConnecting(); break;
                default: DrawLobby(); break;
            }

            string error = !string.IsNullOrEmpty(_localError) ? _localError : Net.LastError;
            if (!string.IsNullOrEmpty(error))
            {
                GUILayout.Space(8);
                var prev = GUI.color;
                GUI.color = new Color(1f, 0.6f, 0.6f);
                GUILayout.Label(error);
                GUI.color = prev;
            }
            GUILayout.EndArea();
        }

        private void DrawOffline()
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label("名前", GUILayout.Width(90));
            Net.PlayerName = GUILayout.TextField(Net.PlayerName ?? "", Core.Protocol.MaxNameLength);
            GUILayout.EndHorizontal();
            GUILayout.Space(6);

            GUILayout.BeginHorizontal();
            GUILayout.Label("接続方法", GUILayout.Width(90));
            GUI.enabled = RelaySessionConnector.IsAvailable && !_busy;
            if (GUILayout.Toggle(_mode == Mode.Relay, "オンライン（参加コード）", GUI.skin.button)) _mode = Mode.Relay;
            GUI.enabled = !_busy;
            if (GUILayout.Toggle(_mode == Mode.Direct, "直接接続（IP）", GUI.skin.button)) _mode = Mode.Direct;
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            if (!RelaySessionConnector.IsAvailable)
            {
                GUILayout.Label("<size=12>" + RelaySessionConnector.UnavailableReason + "</size>", RichLabel(12));
            }
            GUILayout.Space(10);

            GUI.enabled = !_busy;
            if (_mode == Mode.Relay)
            {
                if (GUILayout.Button("部屋を作る（ホスト）", GUILayout.Height(40))) HostRelay();
                GUILayout.Space(6);
                GUILayout.BeginHorizontal();
                GUILayout.Label("参加コード", GUILayout.Width(90));
                _joinCode = GUILayout.TextField(_joinCode, 12);
                if (GUILayout.Button("参加", GUILayout.Width(90))) JoinRelay();
                GUILayout.EndHorizontal();
            }
            else
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label("ポート", GUILayout.Width(90));
                _port = GUILayout.TextField(_port, 5);
                GUILayout.EndHorizontal();
                if (GUILayout.Button("部屋を作る（ホスト）", GUILayout.Height(40)))
                {
                    if (TryPort(out var port)) Net.StartHostDirect(port);
                }
                GUILayout.Space(6);
                GUILayout.BeginHorizontal();
                GUILayout.Label("ホストIP", GUILayout.Width(90));
                _address = GUILayout.TextField(_address, 64);
                if (GUILayout.Button("参加", GUILayout.Width(90)))
                {
                    if (TryPort(out var port)) Net.StartClientDirect(_address, port);
                }
                GUILayout.EndHorizontal();
            }
            GUI.enabled = true;

            GUILayout.FlexibleSpace();
            if (GUILayout.Button("タイトルに戻る")) _requestedOpen = false;
        }

        private void DrawConnecting()
        {
            GUILayout.Label("接続中…");
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("キャンセル")) Net.Stop();
        }

        private void DrawLobby()
        {
            var lobby = Net.Client.Lobby;
            bool isHost = Net.IsHost;

            if (lobby != null && !string.IsNullOrEmpty(lobby.JoinCode))
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label($"<b>参加コード: {lobby.JoinCode}</b>", RichLabel(18));
                if (GUILayout.Button("コピー", GUILayout.Width(80))) GUIUtility.systemCopyBuffer = lobby.JoinCode;
                GUILayout.EndHorizontal();
            }
            else if (isHost && !Net.UsingRelay)
            {
                GUILayout.Label($"直接接続でホスト中（ポート {_port}）。他の人は「ホストIP」にこの PC の IP を入力して参加します。");
            }

            GUILayout.Space(6);
            if (lobby == null)
            {
                GUILayout.Label("ロビー情報を待っています…");
            }
            else
            {
                GUILayout.Label($"参加者 {lobby.Players.Count} / {lobby.MaxPlayers}（{lobby.MinPlayers}人から開始可）");
                foreach (var p in lobby.Players)
                {
                    GUILayout.Label($"・{p.Name}{(p.IsHost ? "（ホスト）" : "")}");
                }
                if (lobby.GameInProgress)
                {
                    GUILayout.Label("ゲーム進行中");
                }
            }

            GUILayout.Space(8);
            if (isHost && Net.Host != null)
            {
                Net.AllowUnderMinPlayers = GUILayout.Toggle(Net.AllowUnderMinPlayers, " テスト用：人数が足りなくても開始できる");
                Net.Host.AllowUnderMinPlayers = Net.AllowUnderMinPlayers;
                bool canStart = Net.Host.CanStart(out var reason);
                GUI.enabled = canStart;
                if (GUILayout.Button("ゲーム開始", GUILayout.Height(40)))
                {
                    if (!Net.HostStartGame(out var err)) Net.Client.AddNotice(err);
                }
                GUI.enabled = true;
                if (!canStart && reason != null) GUILayout.Label("<size=12>" + reason + "</size>", RichLabel(12));
            }
            else
            {
                GUILayout.Label("ホストの開始を待っています…");
            }

            GUILayout.Space(6);
            _noticeScroll = GUILayout.BeginScrollView(_noticeScroll, GUILayout.Height(110));
            foreach (var n in Net.Client.Notices) GUILayout.Label("<size=12>" + n + "</size>", RichLabel(12));
            GUILayout.EndScrollView();

            GUILayout.FlexibleSpace();
            if (GUILayout.Button(isHost ? "部屋を閉じる" : "退出する"))
            {
                _requestedOpen = true;
                Net.Stop();
            }
        }

        private async void HostRelay()
        {
            _localError = "";
            _busy = true;
            try { await Net.StartHostRelayAsync(); }
            finally { _busy = false; }
        }

        private async void JoinRelay()
        {
            _localError = "";
            _busy = true;
            try { await Net.JoinRelayAsync(_joinCode); }
            finally { _busy = false; }
        }

        private bool TryPort(out ushort port)
        {
            _localError = "";
            if (ushort.TryParse(_port, out port) && port > 0) return true;
            _localError = "ポート番号が正しくありません";
            return false;
        }

        private static GUIStyle RichLabel(int size)
        {
            var s = new GUIStyle(GUI.skin.label) { richText = true, fontSize = size, wordWrap = true };
            return s;
        }
    }
}
