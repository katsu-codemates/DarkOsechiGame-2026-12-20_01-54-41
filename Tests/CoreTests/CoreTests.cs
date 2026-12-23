using System;
using System.Collections.Generic;
using System.Linq;
using DarkOsechi.Core;
using Xunit;

namespace DarkOsechi.Tests
{
    public class GridShapeTests
    {
        [Fact]
        public void Rotation_FourTimes_ReturnsOriginal()
        {
            foreach (var food in Catalog.Foods)
            {
                var s = food.Shape;
                Assert.True(s.Rotated(4).SameCellsAs(s), food.Name);
                Assert.True(s.Rotated(1).Rotated(1).Rotated(1).Rotated(1).SameCellsAs(s), food.Name);
                Assert.Equal(s.Area, s.Rotated(1).Area);
            }
        }

        [Fact]
        public void Rotation_ClockwiseOfL()
        {
            // #.      ###
            // #.  ->  #..
            // ##
            var l = GridShape.Parse("#./#./##");
            Assert.Equal("###/#..", l.Rotated(1).ToString());
            Assert.Equal(3, l.Rotated(1).Width);
            Assert.Equal(2, l.Rotated(1).Height);
        }
    }

    public class SetupTests
    {
        [Theory]
        [InlineData(3)]
        [InlineData(4)]
        [InlineData(6)]
        public void Tiling_CoversBoardExactly(int seed)
        {
            var rng = new Random(seed);
            for (int i = 0; i < 200; i++)
            {
                var ids = GameSetup.GenerateTiling(5, 5, rng);
                Assert.Equal(25, ids.Sum(id => Catalog.GetFood(id).Shape.Area));
            }
        }

        [Theory]
        [InlineData(3)]
        [InlineData(4)]
        [InlineData(5)]
        [InlineData(6)]
        public void Create_DealsAllPanelsEvenly(int players)
        {
            var game = GameSetup.Create(new GameConfig(), Names(players), new Random(players));
            Assert.Equal(3, game.Tiers.Count);
            int total = game.Panels.Count;
            for (int p = 0; p < players; p++)
            {
                int n = game.HandCount(p);
                Assert.InRange(n, total / players, total / players + 1);
            }
            Assert.Equal(75, game.Panels.Sum(p => p.Food.Shape.Area));
            Assert.All(game.Tiers, t => Assert.InRange(t.UnknowingPlayer, 0, players - 1));
            Assert.Equal(3, game.Tiers.Select(t => t.ThemeId).Distinct().Count());
            Assert.Equal(GamePhase.Placing, game.Phase);
        }

        internal static List<string> Names(int n) => Enumerable.Range(1, n).Select(i => $"P{i}").ToList();
    }

    public class RuleTests
    {
        [Fact]
        public void Place_RejectsWrongTurnOverlapAndOutOfBounds()
        {
            var game = GameSetup.Create(new GameConfig(), SetupTests.Names(3), new Random(1), firstPlayer: 0);
            int other = 1;
            var mine = game.HandOf(0).First();
            var theirs = game.HandOf(other).First();

            Assert.Equal(PlaceError.NotYourTurn, game.TryPlace(other, new Placement(theirs.Id, 0, 0, 0, 0)));
            Assert.Equal(PlaceError.NotYourPanel, game.TryPlace(0, new Placement(theirs.Id, 0, 0, 0, 0)));
            Assert.Equal(PlaceError.OutOfBounds, game.TryPlace(0, new Placement(mine.Id, 0, 5, 5, 0)));
            Assert.Equal(PlaceError.InvalidTier, game.TryPlace(0, new Placement(mine.Id, 3, 0, 0, 0)));

            Assert.Equal(PlaceError.None, game.TryPlace(0, new Placement(mine.Id, 0, 0, 0, 0)));
            Assert.Equal(1, game.CurrentPlayer);
            Assert.Equal(PlaceError.NotYourPanel, game.TryPlace(1, new Placement(mine.Id, 1, 0, 0, 0)));

            // 置いたパネルの最初のマスに、次のパネルの最初のマスを重ねる
            var next = game.HandOf(1).First();
            var a = mine.Food.Shape.Cells[0];
            var b = next.Food.Shape.Cells[0];
            var err = game.TryPlace(1, new Placement(next.Id, 0, a.X - b.X, a.Y - b.Y, 0));
            Assert.Contains(err, new[] { PlaceError.Overlap, PlaceError.OutOfBounds });
            Assert.Equal(1, game.CurrentPlayer);
        }

        [Fact]
        public void RandomPlayout_AlwaysTerminatesAndCellsMatchPanels()
        {
            for (int seed = 0; seed < 50; seed++)
            {
                var rng = new Random(seed);
                var game = GameSetup.Create(new GameConfig(), SetupTests.Names(3 + seed % 4), rng);
                int guard = 0;
                while (game.Phase == GamePhase.Placing)
                {
                    Assert.True(guard++ < 1000);
                    int p = game.CurrentPlayer;
                    Assert.True(game.HasAnyLegalMove(p));
                    var moves = LegalMoves(game, p).ToList();
                    var m = moves[rng.Next(moves.Count)];
                    Assert.Equal(PlaceError.None, game.TryPlace(p, m));
                }

                // 盤面上のマス数 = 置かれたパネルの面積合計
                int filled = game.Tiers.Sum(t => t.Width * t.Height - t.EmptyCount);
                int placedArea = game.Panels.Where(x => x.IsPlaced).Sum(x => x.Food.Shape.Area);
                Assert.Equal(placedArea, filled);
                // 終了時は誰も置けない
                for (int i = 0; i < game.PlayerCount; i++) Assert.False(game.HasAnyLegalMove(i));
            }
        }

        [Fact]
        public void Disconnect_SkipsCurrentPlayer()
        {
            var game = GameSetup.Create(new GameConfig(), SetupTests.Names(3), new Random(2), firstPlayer: 0);
            game.SetConnected(0, false);
            Assert.Equal(1, game.CurrentPlayer);
            var m = LegalMoves(game, 1).First();
            game.TryPlace(1, m);
            Assert.Equal(2, game.CurrentPlayer);
            m = LegalMoves(game, 2).First();
            game.TryPlace(2, m);
            Assert.Equal(1, game.CurrentPlayer); // 0 は切断中なので飛ばす
        }

        internal static IEnumerable<Placement> LegalMoves(OsechiGame game, int player)
        {
            foreach (var panel in game.HandOf(player).ToList())
            for (int t = 0; t < game.Tiers.Count; t++)
            for (int r = 0; r < 4; r++)
            for (int y = 0; y < 5; y++)
            for (int x = 0; x < 5; x++)
            {
                var p = new Placement(panel.Id, t, x, y, r);
                if (game.Validate(player, p) == PlaceError.None) yield return p;
            }
        }
    }

    public class ProtocolTests
    {
        [Fact]
        public void View_RoundTrip_AndHidesTheme()
        {
            var game = GameSetup.Create(new GameConfig(), SetupTests.Names(4), new Random(7), firstPlayer: 0);
            var m = RuleTests.LegalMoves(game, 0).First();
            game.TryPlace(0, m);

            for (int viewer = 0; viewer < 4; viewer++)
            {
                var view = PlayerView.Build(game, viewer);
                Assert.True(PlayerView.TryDeserialize(view.Serialize(), out var back));
                Assert.Equal(viewer, back.YourIndex);
                Assert.Equal(game.CurrentPlayer, back.CurrentPlayer);
                Assert.Equal(game.HandCount(viewer), back.Hand.Count);
                Assert.Single(back.Placed);
                Assert.Equal(m.PanelId, back.Placed[0].PanelId);
                for (int t = 0; t < 3; t++)
                {
                    int expected = game.Tiers[t].UnknowingPlayer == viewer ? PlayerView.ThemeHidden : game.Tiers[t].ThemeId;
                    Assert.Equal(expected, back.Tiers[t].ThemeId);
                    Assert.Equal(game.Tiers[t].Get(m.X, m.Y), back.Tiers[t].Get(m.X, m.Y));
                }
                // 他人の手札の中身は含まれない
                Assert.All(back.Hand, h => Assert.Equal(viewer, game.GetPanel(h.PanelId).Owner));
            }
        }

        [Fact]
        public void Lobby_And_Place_RoundTrip()
        {
            var lobby = new LobbyState { MinPlayers = 3, MaxPlayers = 6, JoinCode = "ABC123" };
            lobby.Players.Add(new LobbyPlayer { ClientId = 0, Name = "ホスト", IsHost = true });
            lobby.Players.Add(new LobbyPlayer { ClientId = 42, Name = "ゲスト", IsHost = false });
            Assert.True(LobbyState.TryDeserialize(lobby.Serialize(), out var back));
            Assert.Equal("ABC123", back.JoinCode);
            Assert.Equal(2, back.Players.Count);
            Assert.Equal(42UL, back.Players[1].ClientId);
            Assert.Equal("ゲスト", back.Players[1].Name);

            Assert.True(PlaceRequest.TryDeserialize(PlaceRequest.Serialize(new Placement(12, 2, 3, 4, 1)), out var p));
            Assert.Equal((12, 2, 3, 4, 1), (p.PanelId, p.Tier, p.X, p.Y, p.Rotation));
        }

        [Fact]
        public void Garbage_IsRejected()
        {
            Assert.False(PlayerView.TryDeserialize(new byte[] { 99, 1, 2 }, out _));
            Assert.False(PlayerView.TryDeserialize(new byte[] { Protocol.Version, 1 }, out _));
            Assert.False(LobbyState.TryDeserialize(null, out _));
        }
    }

    /// <summary>ネットワークなしでホストと複数クライアントを繋いで流れを確認する。</summary>
    public class HostSessionTests
    {
        private sealed class LoopbackSender : IMessageSender
        {
            public readonly Dictionary<ulong, ClientState> Clients = new Dictionary<ulong, ClientState>();
            public void Send(ulong clientId, string messageName, byte[] payload)
            {
                if (Clients.TryGetValue(clientId, out var c)) c.HandleMessage(messageName, payload);
            }
        }

        [Fact]
        public void FullFlow_LobbyStartPlaceDisconnect()
        {
            var net = new LoopbackSender();
            var host = new HostSession(net, 0, new GameConfig(), seed: 3);
            foreach (ulong id in new ulong[] { 0, 1, 2 }) net.Clients[id] = new ClientState();

            host.OnClientConnected(0, "ホスト");
            host.OnClientConnected(1, "ホスト"); // 重複名は番号付き
            Assert.False(host.CanStart(out _));
            host.OnClientConnected(2, "  three\n ");

            Assert.Equal(3, net.Clients[2].Lobby.Players.Count);
            Assert.Equal("ホスト2", net.Clients[2].Lobby.Players[1].Name);
            Assert.Equal("three", net.Clients[2].Lobby.Players[2].Name);

            Assert.True(host.StartGame(out _));
            Assert.False(host.CanAccept(9, out _));
            Assert.All(net.Clients.Values, c => Assert.NotNull(c.View));
            Assert.All(net.Clients.Values, c => Assert.True(c.Lobby.GameInProgress));

            // 手番の人がクライアント経由で置く
            var turnClient = net.Clients.Values.Single(c => c.View.IsYourTurn);
            ulong turnId = net.Clients.Single(kv => kv.Value == turnClient).Key;
            var v = turnClient.View;
            Placement move = default;
            bool found = false;
            foreach (var h in v.Hand)
            {
                for (int y = 0; y < 5 && !found; y++)
                for (int x = 0; x < 5 && !found; x++)
                    if (v.Fits(h.FoodId, 0, x, y, 0)) { move = new Placement(h.PanelId, 0, x, y, 0); found = true; }
                if (found) break;
            }
            Assert.True(found);
            host.OnMessage(turnId, Protocol.MsgPlace, PlaceRequest.Serialize(move));
            Assert.All(net.Clients.Values, c => Assert.Single(c.View.Placed));
            Assert.False(net.Clients[turnId].View.IsYourTurn);

            // 手番でない人の不正リクエストは拒否されて通知が届く
            int before = net.Clients[turnId].Notices.Count;
            host.OnMessage(turnId, Protocol.MsgPlace, PlaceRequest.Serialize(new Placement(v.Hand[0].PanelId, 1, 0, 0, 0)));
            Assert.Equal(before + 1, net.Clients[turnId].Notices.Count);
            Assert.All(net.Clients.Values, c => Assert.Single(c.View.Placed));

            // 現在の手番の人が切断したら次へ
            var cur = net.Clients.Single(kv => kv.Value.View.IsYourTurn).Key;
            net.Clients.Remove(cur);
            host.OnClientDisconnected(cur);
            Assert.All(net.Clients.Values, c => Assert.False(c.View.Players[c.View.CurrentPlayer].Name == host.Game.PlayerNames[host.Game.CurrentPlayer] && !c.View.Players[c.View.CurrentPlayer].Connected));
            Assert.True(host.Game.IsConnected(host.Game.CurrentPlayer));

            host.ReturnToLobby(net.Clients.Keys);
            Assert.False(host.GameInProgress);
            Assert.Equal(2, host.LobbyPlayers.Count);
            Assert.All(net.Clients.Values, c => Assert.Null(c.View));
        }
    }
}
