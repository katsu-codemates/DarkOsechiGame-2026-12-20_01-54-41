using System;
using System.Collections.Generic;

namespace DarkOsechi.Core
{
    /// <summary>ホストからクライアントへ送る手段。Unity 側では NGO の名前付きメッセージで実装する。</summary>
    public interface IMessageSender
    {
        void Send(ulong clientId, string messageName, byte[] payload);
    }

    /// <summary>
    /// ホスト（サーバー）側のロビーとゲーム進行。通信手段から独立しているのでテスト可能。
    /// 接続 ID（NGO の clientId）とプレイヤー番号の対応もここで管理する。
    /// </summary>
    public sealed class HostSession
    {
        private readonly IMessageSender _sender;
        private readonly ulong _hostClientId;
        private readonly List<LobbyPlayer> _lobby = new List<LobbyPlayer>();
        // ゲーム中: プレイヤー番号 → clientId
        private readonly List<ulong> _seatToClient = new List<ulong>();
        private Random _rng;
        private readonly List<int> _pendingSkips = new List<int>();

        public GameConfig Config { get; }
        public OsechiGame Game { get; private set; }
        public string JoinCode { get; set; } = "";

        /// <summary>テスト用: 最少人数未満でも開始できるようにする。</summary>
        public bool AllowUnderMinPlayers { get; set; }

        public IReadOnlyList<LobbyPlayer> LobbyPlayers => _lobby;
        public bool GameInProgress => Game != null;

        /// <summary>ホストの画面などに出すログ。</summary>
        public event Action<string> Log;

        public HostSession(IMessageSender sender, ulong hostClientId, GameConfig config, int? seed = null)
        {
            _sender = sender ?? throw new ArgumentNullException(nameof(sender));
            _hostClientId = hostClientId;
            Config = config ?? new GameConfig();
            _rng = seed.HasValue ? new Random(seed.Value) : new Random();
        }

        // ------------------------------------------------------------ 接続

        /// <summary>接続を受け入れるか（NGO の ConnectionApproval から呼ぶ）。</summary>
        public bool CanAccept(ulong clientId, out string reason)
        {
            if (clientId == _hostClientId) { reason = null; return true; }
            if (GameInProgress) { reason = "ゲームが進行中のため参加できません"; return false; }
            if (_lobby.Count >= Config.MaxPlayers) { reason = $"満員です（最大{Config.MaxPlayers}人）"; return false; }
            reason = null;
            return true;
        }

        public void OnClientConnected(ulong clientId, string requestedName)
        {
            if (FindLobby(clientId) != null) return;
            string name = MakeUniqueName(Protocol.SanitizeName(requestedName, $"プレイヤー{_lobby.Count + 1}"));
            _lobby.Add(new LobbyPlayer { ClientId = clientId, Name = name, IsHost = clientId == _hostClientId });
            Log?.Invoke($"{name} が参加しました");
            BroadcastLobby();
        }

        public void OnClientDisconnected(ulong clientId)
        {
            var lp = FindLobby(clientId);
            if (lp == null) return;

            if (!GameInProgress)
            {
                _lobby.Remove(lp);
                Log?.Invoke($"{lp.Name} が退出しました");
                BroadcastLobby();
                return;
            }

            int seat = _seatToClient.IndexOf(clientId);
            if (seat >= 0)
            {
                Game.SetConnected(seat, false);
                Log?.Invoke($"{lp.Name} の接続が切れました（手番は飛ばされます）");
                BroadcastNotice($"{lp.Name} の接続が切れました");
                FlushSkipNotices();
                BroadcastViews();
            }
        }

        // ------------------------------------------------------------ 開始

        public bool CanStart(out string reason)
        {
            if (GameInProgress) { reason = "すでに開始しています"; return false; }
            if (_lobby.Count > Config.MaxPlayers) { reason = $"人数が多すぎます（最大{Config.MaxPlayers}人）"; return false; }
            if (_lobby.Count < Config.MinPlayers && !AllowUnderMinPlayers)
            {
                reason = $"{Config.MinPlayers}人以上必要です（現在{_lobby.Count}人）";
                return false;
            }
            if (_lobby.Count == 0) { reason = "プレイヤーがいません"; return false; }
            reason = null;
            return true;
        }

        public bool StartGame(out string reason)
        {
            if (!CanStart(out reason)) return false;

            // 座席順 = ロビーの並びをシャッフルしたもの（時計回りの順番）。
            var seats = new List<LobbyPlayer>(_lobby);
            for (int i = seats.Count - 1; i > 0; i--)
            {
                int j = _rng.Next(i + 1);
                (seats[i], seats[j]) = (seats[j], seats[i]);
            }
            _lobby.Clear();
            _lobby.AddRange(seats);

            _seatToClient.Clear();
            var names = new List<string>();
            foreach (var p in seats)
            {
                _seatToClient.Add(p.ClientId);
                names.Add(p.Name);
            }

            Game = GameSetup.Create(Config, names, _rng);
            Game.PlayerSkipped += seat => _pendingSkips.Add(seat);
            Log?.Invoke($"ゲーム開始（{names.Count}人、一番手: {Game.PlayerNames[Game.CurrentPlayer]}）");

            BroadcastLobby();
            BroadcastViews();
            BroadcastNotice($"ゲーム開始！一番手は {Game.PlayerNames[Game.CurrentPlayer]} さん");
            return true;
        }

        /// <summary>ゲームを破棄してロビーに戻す（切断者はロビーから外す）。</summary>
        public void ReturnToLobby(IEnumerable<ulong> connectedClientIds)
        {
            var connected = new HashSet<ulong>(connectedClientIds);
            _lobby.RemoveAll(p => !connected.Contains(p.ClientId));
            Game = null;
            _seatToClient.Clear();
            BroadcastLobby();
        }

        // ------------------------------------------------------------ 受信

        public void OnMessage(ulong senderClientId, string messageName, byte[] payload)
        {
            switch (messageName)
            {
                case Protocol.MsgPlace:
                    HandlePlace(senderClientId, payload);
                    break;
            }
        }

        private void HandlePlace(ulong clientId, byte[] payload)
        {
            if (!GameInProgress) return;
            if (!PlaceRequest.TryDeserialize(payload, out var placement)) return;
            int seat = _seatToClient.IndexOf(clientId);
            if (seat < 0) return;

            var err = Game.TryPlace(seat, placement);
            if (err != PlaceError.None)
            {
                _sender.Send(clientId, Protocol.MsgNotice, Notice.Serialize(DescribeError(err)));
                // 見た目がずれている可能性があるので最新を送り直す。
                SendView(seat);
                return;
            }

            var panel = Game.GetPanel(placement.PanelId);
            string msg = $"{Game.PlayerNames[seat]} が {panel.Food.Name} を {placement.Tier + 1}段目に置きました";
            if (Game.Tiers[placement.Tier].IsComplete) msg += $"（{placement.Tier + 1}段目 完成！）";
            BroadcastNotice(msg);
            FlushSkipNotices();

            if (Game.Phase == GamePhase.PlacementFinished)
            {
                BroadcastNotice(Game.AllTiersComplete
                    ? "全段完成！（投票フェーズは未実装）"
                    : "誰も置けなくなりました。おせちが完成しなかったので全員の負け…");
            }
            BroadcastViews();
        }

        public static string DescribeError(PlaceError err)
        {
            switch (err)
            {
                case PlaceError.GameNotInPlacing: return "今は置けません";
                case PlaceError.NotYourTurn: return "あなたの手番ではありません";
                case PlaceError.UnknownPanel:
                case PlaceError.NotYourPanel: return "そのパネルは持っていません";
                case PlaceError.AlreadyPlaced: return "そのパネルはもう置かれています";
                case PlaceError.InvalidTier: return "その段はありません";
                case PlaceError.RotationNotAllowed: return "回転はできません";
                case PlaceError.OutOfBounds: return "おせちからはみ出しています";
                case PlaceError.Overlap: return "他の食材と重なっています";
                default: return "置けません";
            }
        }

        // ------------------------------------------------------------ 送信

        public void BroadcastLobby()
        {
            var bytes = BuildLobbyState().Serialize();
            foreach (var p in _lobby) _sender.Send(p.ClientId, Protocol.MsgLobby, bytes);
        }

        public LobbyState BuildLobbyState()
        {
            var s = new LobbyState
            {
                MinPlayers = Config.MinPlayers,
                MaxPlayers = Config.MaxPlayers,
                JoinCode = JoinCode ?? "",
                GameInProgress = GameInProgress,
            };
            foreach (var p in _lobby) s.Players.Add(new LobbyPlayer { ClientId = p.ClientId, Name = p.Name, IsHost = p.IsHost });
            return s;
        }

        /// <summary>全員にそれぞれ専用のビューを送る（お題・手札が人によって違う）。</summary>
        public void BroadcastViews()
        {
            if (!GameInProgress) return;
            for (int seat = 0; seat < _seatToClient.Count; seat++)
            {
                if (Game.IsConnected(seat)) SendView(seat);
            }
        }

        /// <summary>途中でシーンを読み込んだクライアントなどに最新状態を送り直す。</summary>
        public void ResendStateTo(ulong clientId)
        {
            if (FindLobby(clientId) != null) _sender.Send(clientId, Protocol.MsgLobby, BuildLobbyState().Serialize());
            int seat = _seatToClient.IndexOf(clientId);
            if (GameInProgress && seat >= 0) SendView(seat);
        }

        private void SendView(int seat)
        {
            _sender.Send(_seatToClient[seat], Protocol.MsgView, PlayerView.Build(Game, seat).Serialize());
        }

        public void BroadcastNotice(string text)
        {
            var bytes = Notice.Serialize(text);
            foreach (var p in _lobby) _sender.Send(p.ClientId, Protocol.MsgNotice, bytes);
        }

        // ------------------------------------------------------------ 補助

        private void FlushSkipNotices()
        {
            foreach (var seat in _pendingSkips)
            {
                // 切断中の人は毎回スキップされるので通知しない。
                if (Game.IsConnected(seat)) BroadcastNotice($"{Game.PlayerNames[seat]} は置ける場所がないためスキップ");
            }
            _pendingSkips.Clear();
        }

        private LobbyPlayer FindLobby(ulong clientId)
        {
            foreach (var p in _lobby) if (p.ClientId == clientId) return p;
            return null;
        }

        private string MakeUniqueName(string name)
        {
            string candidate = name;
            int n = 2;
            while (_lobby.Exists(p => p.Name == candidate)) candidate = $"{name}{n++}";
            return candidate;
        }
    }
}
