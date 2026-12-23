using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using DarkOsechi.Core;
using Unity.Collections;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using UnitySceneManager = UnityEngine.SceneManagement.SceneManager;

namespace DarkOsechi.Network
{
    public enum ConnectionStatus
    {
        Offline,
        Connecting,
        /// <summary>ホストとしてロビー/ゲームを開いている。</summary>
        Hosting,
        /// <summary>クライアントとして接続済み。</summary>
        Connected,
    }

    /// <summary>
    /// マルチプレイの窓口。ゲーム起動時に自動生成され、シーンをまたいで残る。
    ///
    /// 通信はすべて NGO の名前付きメッセージ（CustomMessagingManager）で行い、
    /// NetworkObject/NetworkVariable は使わない。ターン制で状態が小さく、
    /// 「プレイヤーごとに見せる情報が違う（お題・手札）」ため、ホストが各人専用のビューを送る方式にしている。
    ///
    /// ホスト = サーバー兼クライアント。ゲームの正しい状態は <see cref="HostSession"/> だけが持ち、
    /// クライアントは <see cref="Client"/> に届いた最新状態を表示し、操作はリクエストとして送るだけ。
    /// </summary>
    [DefaultExecutionOrder(-1000)]
    public sealed class OsechiNetwork : MonoBehaviour, IMessageSender
    {
        public const string TitleSceneName = "00_Title";
        public const string GameSceneName = "01_Game";
        public const ushort DefaultPort = 7777;
        private const int MaxPayloadBytes = 64 * 1024;

        private static readonly string[] AllMessages =
        {
            Protocol.MsgLobby, Protocol.MsgView, Protocol.MsgNotice, Protocol.MsgPlace,
        };

        public static OsechiNetwork Instance { get; private set; }

        public NetworkManager Net { get; private set; }
        public UnityTransport Transport { get; private set; }

        /// <summary>自分の画面に出す状態（ホストも含む全員が持つ）。</summary>
        public ClientState Client { get; } = new ClientState();

        /// <summary>ホストのときだけ存在する。</summary>
        public HostSession Host { get; private set; }

        public GameConfig Config { get; } = new GameConfig();

        public ConnectionStatus Status { get; private set; } = ConnectionStatus.Offline;

        /// <summary>最後のエラーや切断理由（UI 表示用）。</summary>
        public string LastError { get; private set; } = "";

        public bool IsHost => Net != null && Net.IsListening && Net.IsServer;
        public bool UsingRelay { get; private set; }

        public string PlayerName { get; set; } = "";

        /// <summary>テスト用：3人未満でも開始可能にする。</summary>
        public bool AllowUnderMinPlayers { get; set; }

        public event Action StatusChanged;

        private readonly Dictionary<ulong, string> _pendingNames = new Dictionary<ulong, string>();
        private bool _handlersRegistered;

        // ------------------------------------------------------------ 起動

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Instance = null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Bootstrap()
        {
            if (Instance != null) return;
            var go = new GameObject("[OsechiNetwork]");
            // コンポーネント設定が終わるまで Awake/OnEnable を走らせない
            go.SetActive(false);

            var transport = go.AddComponent<UnityTransport>();
            var nm = go.AddComponent<NetworkManager>();
            nm.NetworkConfig = new NetworkConfig
            {
                NetworkTransport = transport,
                ConnectionApproval = true,
                EnableSceneManagement = true,
            };
            nm.RunInBackground = true;

            var self = go.AddComponent<OsechiNetwork>();
            self.Net = nm;
            self.Transport = transport;

            go.AddComponent<DebugUI.LobbyDebugUI>();
            go.AddComponent<DebugUI.GameDebugUI>();

            DontDestroyOnLoad(go);
            go.SetActive(true);
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            if (Net == null) Net = GetComponent<NetworkManager>();
            if (Transport == null) Transport = GetComponent<UnityTransport>();

            Net.ConnectionApprovalCallback = ApproveConnection;
            Net.OnServerStarted += HandleServerStarted;
            Net.OnClientStarted += HandleClientStarted;
            Net.OnClientConnectedCallback += HandleClientConnected;
            Net.OnClientDisconnectCallback += HandleClientDisconnected;
            Net.OnServerStopped += HandleServerStopped;
            Net.OnClientStopped += HandleClientStopped;
            Net.OnTransportFailure += HandleTransportFailure;

            if (string.IsNullOrEmpty(PlayerName))
            {
                PlayerName = PlayerPrefs.GetString("DarkOsechi.PlayerName", "");
            }
        }

        private void OnDestroy()
        {
            if (Instance != this) return;
            Instance = null;
            if (Net == null) return;
            Net.ConnectionApprovalCallback = null;
            Net.OnServerStarted -= HandleServerStarted;
            Net.OnClientStarted -= HandleClientStarted;
            Net.OnClientConnectedCallback -= HandleClientConnected;
            Net.OnClientDisconnectCallback -= HandleClientDisconnected;
            Net.OnServerStopped -= HandleServerStopped;
            Net.OnClientStopped -= HandleClientStopped;
            Net.OnTransportFailure -= HandleTransportFailure;
        }

        // ------------------------------------------------------------ 接続開始/終了（UI から呼ぶ）

        /// <summary>同じ LAN 内 / ポート開放済みでの直接接続ホスト。</summary>
        public bool StartHostDirect(ushort port = DefaultPort)
        {
            if (!PrepareStart()) return false;
            UsingRelay = false;
            Transport.SetConnectionData("127.0.0.1", port, "0.0.0.0");
            CreateHostSession("");
            if (!Net.StartHost())
            {
                Fail("ホストを開始できませんでした（ポートが使用中かもしれません）");
                return false;
            }
            return true;
        }

        public bool StartClientDirect(string address, ushort port = DefaultPort)
        {
            if (!PrepareStart()) return false;
            UsingRelay = false;
            Transport.SetConnectionData(string.IsNullOrWhiteSpace(address) ? "127.0.0.1" : address.Trim(), port);
            SetStatus(ConnectionStatus.Connecting);
            if (!Net.StartClient())
            {
                Fail("接続を開始できませんでした");
                return false;
            }
            return true;
        }

        /// <summary>Unity Relay 経由でホスト（参加コードを発行）。Multiplayer Services パッケージが必要。</summary>
        public async Task<bool> StartHostRelayAsync()
        {
            if (!RelaySessionConnector.IsAvailable)
            {
                Fail(RelaySessionConnector.UnavailableReason);
                return false;
            }
            if (!PrepareStart()) return false;
            UsingRelay = true;
            SetStatus(ConnectionStatus.Connecting);
            // セッション作成時に SDK が NetworkManager.StartHost() を呼ぶので、その前にホスト状態を用意する
            CreateHostSession("");
            try
            {
                string code = await RelaySessionConnector.HostAsync(Config.MaxPlayers);
                if (Host != null)
                {
                    Host.JoinCode = code;
                    Host.BroadcastLobby();
                }
                return true;
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                await StopAsync();
                Fail("Relay でのホスト開始に失敗しました: " + e.Message);
                return false;
            }
        }

        public async Task<bool> JoinRelayAsync(string joinCode)
        {
            if (!RelaySessionConnector.IsAvailable)
            {
                Fail(RelaySessionConnector.UnavailableReason);
                return false;
            }
            if (string.IsNullOrWhiteSpace(joinCode))
            {
                Fail("参加コードを入力してください");
                return false;
            }
            if (!PrepareStart()) return false;
            UsingRelay = true;
            SetStatus(ConnectionStatus.Connecting);
            try
            {
                await RelaySessionConnector.JoinAsync(joinCode.Trim().ToUpperInvariant());
                return true;
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                await StopAsync();
                Fail("参加に失敗しました: " + e.Message);
                return false;
            }
        }

        /// <summary>切断してタイトルに戻る。</summary>
        public async Task StopAsync()
        {
            // 先に Offline にしておくと、Shutdown で呼ばれる HandleClientStopped が「切断エラー」扱いしない
            SetStatus(ConnectionStatus.Offline);
            bool relay = UsingRelay;
            UsingRelay = false;
            if (relay) await RelaySessionConnector.LeaveAsync();
            if (Net != null && Net.IsListening && !Net.ShutdownInProgress)
            {
                Net.Shutdown();
            }
            Host = null;
            Client.Clear();
            LoadTitleLocally();
        }

        public void Stop() => _ = StopAsync();

        private bool PrepareStart()
        {
            if (Net.IsListening || Net.ShutdownInProgress)
            {
                Fail("すでに接続中です");
                return false;
            }
            LastError = "";
            Client.Clear();
            Host = null;
            _pendingNames.Clear();
            _handlersRegistered = false;

            PlayerName = Protocol.SanitizeName(PlayerName, "名無し");
            PlayerPrefs.SetString("DarkOsechi.PlayerName", PlayerName);
            Net.NetworkConfig.ConnectionData = Encoding.UTF8.GetBytes(PlayerName);
            return true;
        }

        private void CreateHostSession(string joinCode)
        {
            Host = new HostSession(this, NetworkManager.ServerClientId, Config) { JoinCode = joinCode };
            Host.AllowUnderMinPlayers = AllowUnderMinPlayers;
            Host.Log += msg => Debug.Log("[Host] " + msg);
        }

        // ------------------------------------------------------------ ゲーム進行（UI から呼ぶ）

        public bool HostStartGame(out string reason)
        {
            reason = null;
            if (!IsHost || Host == null) { reason = "ホストではありません"; return false; }
            Host.AllowUnderMinPlayers = AllowUnderMinPlayers;
            if (!Host.StartGame(out reason)) return false;

            var status = Net.SceneManager.LoadScene(GameSceneName, UnityEngine.SceneManagement.LoadSceneMode.Single);
            if (status != SceneEventProgressStatus.Started)
            {
                Debug.LogWarning($"ゲームシーンの読み込みを開始できませんでした: {status}");
            }
            return true;
        }

        /// <summary>ゲームを終えてロビー（タイトルシーン）に全員で戻る。</summary>
        public void HostReturnToLobby()
        {
            if (!IsHost || Host == null) return;
            Host.ReturnToLobby(Net.ConnectedClientsIds);
            Net.SceneManager.LoadScene(TitleSceneName, UnityEngine.SceneManagement.LoadSceneMode.Single);
        }

        public void RequestPlace(Placement placement)
        {
            if (Net == null || !Net.IsListening) return;
            Send(NetworkManager.ServerClientId, Protocol.MsgPlace, PlaceRequest.Serialize(placement));
        }

        // ------------------------------------------------------------ NGO コールバック

        private void ApproveConnection(NetworkManager.ConnectionApprovalRequest request, NetworkManager.ConnectionApprovalResponse response)
        {
            string name = "";
            try
            {
                if (request.Payload != null && request.Payload.Length <= 256)
                {
                    name = Encoding.UTF8.GetString(request.Payload);
                }
            }
            catch (ArgumentException) { }
            _pendingNames[request.ClientNetworkId] = name;

            string reason = null;
            bool ok = Host == null || Host.CanAccept(request.ClientNetworkId, out reason);
            response.Approved = ok;
            response.Reason = reason;
            response.CreatePlayerObject = false;
            response.Pending = false;
        }

        private void HandleServerStarted()
        {
            if (Host == null) CreateHostSession("");
            RegisterHandlers();
            SetStatus(ConnectionStatus.Hosting);
        }

        private void HandleClientStarted()
        {
            RegisterHandlers();
        }

        private void HandleClientConnected(ulong clientId)
        {
            if (Net.IsServer)
            {
                _pendingNames.TryGetValue(clientId, out var name);
                _pendingNames.Remove(clientId);
                Host?.OnClientConnected(clientId, name);
            }
            else if (clientId == Net.LocalClientId)
            {
                SetStatus(ConnectionStatus.Connected);
            }
        }

        private void HandleClientDisconnected(ulong clientId)
        {
            if (Net.IsServer)
            {
                _pendingNames.Remove(clientId);
                Host?.OnClientDisconnected(clientId);
            }
            else if (clientId == Net.LocalClientId || clientId == NetworkManager.ServerClientId)
            {
                if (!string.IsNullOrEmpty(Net.DisconnectReason)) LastError = Net.DisconnectReason;
                else if (string.IsNullOrEmpty(LastError)) LastError = "ホストとの接続が切れました";
            }
        }

        private void HandleServerStopped(bool wasHost)
        {
            Host = null;
        }

        private void HandleClientStopped(bool wasHost)
        {
            _handlersRegistered = false;
            if (Status == ConnectionStatus.Offline) return;
            if (!wasHost && string.IsNullOrEmpty(LastError))
            {
                LastError = string.IsNullOrEmpty(Net.DisconnectReason) ? "切断されました" : Net.DisconnectReason;
            }
            if (UsingRelay) _ = RelaySessionConnector.LeaveAsync();
            UsingRelay = false;
            Host = null;
            Client.Clear();
            SetStatus(ConnectionStatus.Offline);
            LoadTitleLocally();
        }

        private void HandleTransportFailure()
        {
            LastError = "通信エラーが発生しました";
        }

        // ------------------------------------------------------------ メッセージ送受信

        private void RegisterHandlers()
        {
            if (_handlersRegistered || Net.CustomMessagingManager == null) return;
            foreach (var name in AllMessages)
            {
                string captured = name;
                Net.CustomMessagingManager.RegisterNamedMessageHandler(captured, (sender, reader) => OnNamedMessage(captured, sender, reader));
            }
            _handlersRegistered = true;
        }

        private void OnNamedMessage(string name, ulong sender, FastBufferReader reader)
        {
            if (!TryReadPayload(reader, out var payload)) return;

            if (name == Protocol.MsgPlace)
            {
                // クライアント → サーバー
                if (Net.IsServer) Host?.OnMessage(sender, name, payload);
                return;
            }

            // サーバー → クライアント。サーバー以外からは受け付けない。
            if (sender != NetworkManager.ServerClientId) return;
            Client.HandleMessage(name, payload);
        }

        /// <inheritdoc />
        public void Send(ulong clientId, string messageName, byte[] payload)
        {
            if (Net == null || !Net.IsListening || Net.CustomMessagingManager == null) return;
            using (var writer = new FastBufferWriter(payload.Length + sizeof(int), Allocator.Temp, MaxPayloadBytes + sizeof(int)))
            {
                writer.WriteValueSafe(payload.Length);
                writer.WriteBytesSafe(payload);
                try
                {
                    Net.CustomMessagingManager.SendNamedMessage(messageName, clientId, writer, NetworkDelivery.ReliableFragmentedSequenced);
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"[OsechiNetwork] {messageName} を {clientId} に送れませんでした: {e.Message}");
                }
            }
        }

        private static bool TryReadPayload(FastBufferReader reader, out byte[] payload)
        {
            payload = null;
            try
            {
                reader.ReadValueSafe(out int length);
                if (length < 0 || length > MaxPayloadBytes) return false;
                payload = new byte[length];
                if (length > 0) reader.ReadBytesSafe(ref payload, length);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[OsechiNetwork] 壊れたメッセージを受信しました: " + e.Message);
                return false;
            }
        }

        // ------------------------------------------------------------ 補助

        private void SetStatus(ConnectionStatus status)
        {
            if (Status == status) return;
            Status = status;
            StatusChanged?.Invoke();
        }

        private void Fail(string message)
        {
            LastError = message;
            Debug.LogWarning("[OsechiNetwork] " + message);
            if (!Net.IsListening)
            {
                Host = null;
                SetStatus(ConnectionStatus.Offline);
            }
        }

        private static void LoadTitleLocally()
        {
            if (UnitySceneManager.GetActiveScene().name != TitleSceneName)
            {
                UnitySceneManager.LoadScene(TitleSceneName);
            }
        }
    }
}
