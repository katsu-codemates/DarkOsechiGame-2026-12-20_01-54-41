using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DarkOsechi.Core
{
    /// <summary>
    /// 通信メッセージの定義とシリアライズ。ペイロードはすべて byte[] にしてから
    /// ネットワーク層（NGO の名前付きメッセージ）に載せる。
    /// 先頭にプロトコルバージョンを入れ、食い違ったら読み捨てる。
    /// </summary>
    public static class Protocol
    {
        /// <summary>メッセージ形式やカタログの ID を変えたら上げる。</summary>
        public const byte Version = 1;

        // サーバー → クライアント
        public const string MsgLobby = "DarkOsechi.Lobby";
        public const string MsgView = "DarkOsechi.View";
        public const string MsgNotice = "DarkOsechi.Notice";

        // クライアント → サーバー
        public const string MsgPlace = "DarkOsechi.Place";

        public const int MaxNameLength = 16;

        public static byte[] Write(Action<BinaryWriter> body)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms, Encoding.UTF8))
            {
                w.Write(Version);
                body(w);
                w.Flush();
                return ms.ToArray();
            }
        }

        /// <summary>バージョン不一致・壊れたデータなら false。</summary>
        public static bool TryRead<T>(byte[] data, Func<BinaryReader, T> body, out T value)
        {
            value = default;
            if (data == null || data.Length == 0) return false;
            try
            {
                using (var ms = new MemoryStream(data))
                using (var r = new BinaryReader(ms, Encoding.UTF8))
                {
                    if (r.ReadByte() != Version) return false;
                    value = body(r);
                    return true;
                }
            }
            catch (EndOfStreamException) { return false; }
            catch (IOException) { return false; }
            catch (ArgumentException) { return false; }
        }

        public static string SanitizeName(string name, string fallback)
        {
            if (name == null) return fallback;
            var sb = new StringBuilder();
            foreach (char ch in name.Trim())
            {
                if (char.IsControl(ch)) continue;
                sb.Append(ch);
                if (sb.Length >= MaxNameLength) break;
            }
            return sb.Length == 0 ? fallback : sb.ToString();
        }
    }

    // ------------------------------------------------------------------ ロビー

    public sealed class LobbyPlayer
    {
        public ulong ClientId;
        public string Name;
        public bool IsHost;
    }

    public sealed class LobbyState
    {
        public List<LobbyPlayer> Players = new List<LobbyPlayer>();
        public int MinPlayers;
        public int MaxPlayers;
        /// <summary>Relay 利用時の参加コード（直接接続なら空）。</summary>
        public string JoinCode = "";
        public bool GameInProgress;

        public byte[] Serialize() => Protocol.Write(w =>
        {
            w.Write((byte)MinPlayers);
            w.Write((byte)MaxPlayers);
            w.Write(JoinCode ?? "");
            w.Write(GameInProgress);
            w.Write((byte)Players.Count);
            foreach (var p in Players)
            {
                w.Write(p.ClientId);
                w.Write(p.Name ?? "");
                w.Write(p.IsHost);
            }
        });

        public static bool TryDeserialize(byte[] data, out LobbyState state) => Protocol.TryRead(data, r =>
        {
            var s = new LobbyState
            {
                MinPlayers = r.ReadByte(),
                MaxPlayers = r.ReadByte(),
                JoinCode = r.ReadString(),
                GameInProgress = r.ReadBoolean(),
            };
            int n = r.ReadByte();
            for (int i = 0; i < n; i++)
            {
                s.Players.Add(new LobbyPlayer { ClientId = r.ReadUInt64(), Name = r.ReadString(), IsHost = r.ReadBoolean() });
            }
            return s;
        }, out state);
    }

    // ------------------------------------------------------------------ 配置リクエスト

    public static class PlaceRequest
    {
        public static byte[] Serialize(Placement p) => Protocol.Write(w =>
        {
            w.Write(p.PanelId);
            w.Write((byte)p.Tier);
            w.Write((sbyte)p.X);
            w.Write((sbyte)p.Y);
            w.Write((byte)p.Rotation);
        });

        public static bool TryDeserialize(byte[] data, out Placement placement) => Protocol.TryRead(data, r =>
            new Placement(r.ReadInt32(), r.ReadByte(), r.ReadSByte(), r.ReadSByte(), r.ReadByte()), out placement);
    }

    // ------------------------------------------------------------------ お知らせ

    public static class Notice
    {
        public static byte[] Serialize(string text) => Protocol.Write(w => w.Write(text ?? ""));
        public static bool TryDeserialize(byte[] data, out string text) => Protocol.TryRead(data, r => r.ReadString(), out text);
    }
}
