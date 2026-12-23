using System.Threading.Tasks;
#if DARKOSECHI_UGS_MULTIPLAYER
using System;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Multiplayer;
#endif

namespace DarkOsechi.Network
{
    /// <summary>
    /// Unity Gaming Services の Multiplayer Services（Sessions API）で Relay 経由の部屋を作る/入る。
    /// セッション作成・参加時に SDK が NetworkManager.StartHost()/StartClient() を呼ぶ。
    ///
    /// com.unity.services.multiplayer が入っていないときは asmdef の versionDefines により
    /// DARKOSECHI_UGS_MULTIPLAYER が定義されず、この機能は無効になる（直接接続のみ使える）。
    /// </summary>
    public static class RelaySessionConnector
    {
#if DARKOSECHI_UGS_MULTIPLAYER
        public static bool IsAvailable => true;
        public const string UnavailableReason = "";

        private static ISession _session;

        public static string CurrentCode => _session?.Code ?? "";

        private static async Task EnsureSignedInAsync()
        {
            if (UnityServices.State != ServicesInitializationState.Initialized)
            {
                await UnityServices.InitializeAsync();
            }
            if (!AuthenticationService.Instance.IsSignedIn)
            {
                await AuthenticationService.Instance.SignInAnonymouslyAsync();
            }
        }

        public static async Task<string> HostAsync(int maxPlayers)
        {
            await EnsureSignedInAsync();
            var options = new SessionOptions
            {
                MaxPlayers = maxPlayers,
                // 一覧には出さず、参加コードでだけ入れる部屋にする
                IsPrivate = true,
            }.WithRelayNetwork();
            _session = await MultiplayerService.Instance.CreateSessionAsync(options);
            return _session.Code;
        }

        public static async Task JoinAsync(string joinCode)
        {
            await EnsureSignedInAsync();
            _session = await MultiplayerService.Instance.JoinSessionByCodeAsync(joinCode);
        }

        public static async Task LeaveAsync()
        {
            var session = _session;
            _session = null;
            if (session == null) return;
            try
            {
                await session.LeaveAsync();
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogWarning("[Relay] セッション退出に失敗: " + e.Message);
            }
        }
#else
        public static bool IsAvailable => false;
        public const string UnavailableReason =
            "Relay を使うには Package Manager で Multiplayer Services (com.unity.services.multiplayer) を追加し、" +
            "Project Settings > Services でプロジェクトを UGS にリンクしてください";

        public static string CurrentCode => "";

        public static Task<string> HostAsync(int maxPlayers) =>
            Task.FromException<string>(new System.NotSupportedException(UnavailableReason));

        public static Task JoinAsync(string joinCode) =>
            Task.FromException(new System.NotSupportedException(UnavailableReason));

        public static Task LeaveAsync() => Task.CompletedTask;
#endif
    }
}
