using System.Collections.Generic;

namespace DarkOsechi.Core
{
    /// <summary>
    /// あるプレイヤーから見たゲーム状態。サーバーがプレイヤーごとに作って送る。
    /// 他人の手札の中身・「誰がお題を知らないか」は含めない（含めると改造クライアントで覗けるため）。
    /// </summary>
    public sealed class PlayerView
    {
        public const int ThemeHidden = -1;

        public sealed class PlayerInfo
        {
            public string Name;
            public int HandCount;
            public bool Connected;
        }

        public sealed class TierInfo
        {
            public int Width;
            public int Height;
            /// <summary>お題 ID。自分がこの段のお題を知らない場合は <see cref="ThemeHidden"/>。</summary>
            public int ThemeId;
            /// <summary>Width*Height。各マスに置かれたパネル ID、空きは -1。</summary>
            public int[] Cells;

            public bool IsComplete
            {
                get
                {
                    foreach (var c in Cells) if (c == TierBoard.Empty) return false;
                    return true;
                }
            }

            public int Get(int x, int y) => Cells[y * Width + x];
        }

        public sealed class PlacedPanel
        {
            public int PanelId;
            public int FoodId;
            public int Owner;
            public int Tier;
            public int X;
            public int Y;
            public int Rotation;
            public int PlacedOnMove;
        }

        public sealed class HandPanel
        {
            public int PanelId;
            public int FoodId;
        }

        public int YourIndex;
        public GamePhase Phase;
        public int CurrentPlayer;
        public int MoveCount;
        public bool AllowRotation;
        public List<PlayerInfo> Players = new List<PlayerInfo>();
        public List<TierInfo> Tiers = new List<TierInfo>();
        public List<PlacedPanel> Placed = new List<PlacedPanel>();
        public List<HandPanel> Hand = new List<HandPanel>();

        public bool IsYourTurn => Phase == GamePhase.Placing && CurrentPlayer == YourIndex;

        public PlacedPanel FindPlaced(int panelId)
        {
            foreach (var p in Placed) if (p.PanelId == panelId) return p;
            return null;
        }

        /// <summary>クライアント側の事前チェック用（最終判定はサーバー）。</summary>
        public bool Fits(int foodId, int tier, int x, int y, int rotation)
        {
            if (tier < 0 || tier >= Tiers.Count) return false;
            var t = Tiers[tier];
            foreach (var c in Catalog.GetFood(foodId).Shape.Rotated(rotation).Cells)
            {
                int cx = x + c.X, cy = y + c.Y;
                if (cx < 0 || cy < 0 || cx >= t.Width || cy >= t.Height) return false;
                if (t.Get(cx, cy) != TierBoard.Empty) return false;
            }
            return true;
        }

        public static PlayerView Build(OsechiGame game, int viewer)
        {
            var v = new PlayerView
            {
                YourIndex = viewer,
                Phase = game.Phase,
                CurrentPlayer = game.CurrentPlayer,
                MoveCount = game.MoveCount,
                AllowRotation = game.Config.AllowRotation,
            };
            for (int i = 0; i < game.PlayerCount; i++)
            {
                v.Players.Add(new PlayerInfo { Name = game.PlayerNames[i], HandCount = game.HandCount(i), Connected = game.IsConnected(i) });
            }
            foreach (var t in game.Tiers)
            {
                var cells = new int[t.Width * t.Height];
                for (int y = 0; y < t.Height; y++)
                for (int x = 0; x < t.Width; x++)
                    cells[y * t.Width + x] = t.Get(x, y);
                v.Tiers.Add(new TierInfo
                {
                    Width = t.Width,
                    Height = t.Height,
                    ThemeId = t.UnknowingPlayer == viewer ? ThemeHidden : t.ThemeId,
                    Cells = cells,
                });
            }
            foreach (var p in game.Panels)
            {
                if (p.IsPlaced)
                {
                    v.Placed.Add(new PlacedPanel
                    {
                        PanelId = p.Id, FoodId = p.FoodId, Owner = p.Owner, Tier = p.Tier,
                        X = p.X, Y = p.Y, Rotation = p.Rotation, PlacedOnMove = p.PlacedOnMove,
                    });
                }
                else if (p.Owner == viewer)
                {
                    v.Hand.Add(new HandPanel { PanelId = p.Id, FoodId = p.FoodId });
                }
            }
            return v;
        }

        public byte[] Serialize() => Protocol.Write(w =>
        {
            w.Write((byte)YourIndex);
            w.Write((byte)Phase);
            w.Write((byte)CurrentPlayer);
            w.Write(MoveCount);
            w.Write(AllowRotation);

            w.Write((byte)Players.Count);
            foreach (var p in Players)
            {
                w.Write(p.Name ?? "");
                w.Write((short)p.HandCount);
                w.Write(p.Connected);
            }

            w.Write((byte)Tiers.Count);
            foreach (var t in Tiers)
            {
                w.Write((byte)t.Width);
                w.Write((byte)t.Height);
                w.Write((short)t.ThemeId);
                foreach (var c in t.Cells) w.Write((short)c);
            }

            w.Write((short)Placed.Count);
            foreach (var p in Placed)
            {
                w.Write((short)p.PanelId);
                w.Write((byte)p.FoodId);
                w.Write((byte)p.Owner);
                w.Write((byte)p.Tier);
                w.Write((byte)p.X);
                w.Write((byte)p.Y);
                w.Write((byte)p.Rotation);
                w.Write((short)p.PlacedOnMove);
            }

            w.Write((short)Hand.Count);
            foreach (var h in Hand)
            {
                w.Write((short)h.PanelId);
                w.Write((byte)h.FoodId);
            }
        });

        public static bool TryDeserialize(byte[] data, out PlayerView view) => Protocol.TryRead(data, r =>
        {
            var v = new PlayerView
            {
                YourIndex = r.ReadByte(),
                Phase = (GamePhase)r.ReadByte(),
                CurrentPlayer = r.ReadByte(),
                MoveCount = r.ReadInt32(),
                AllowRotation = r.ReadBoolean(),
            };

            int players = r.ReadByte();
            for (int i = 0; i < players; i++)
                v.Players.Add(new PlayerInfo { Name = r.ReadString(), HandCount = r.ReadInt16(), Connected = r.ReadBoolean() });

            int tiers = r.ReadByte();
            for (int i = 0; i < tiers; i++)
            {
                var t = new TierInfo { Width = r.ReadByte(), Height = r.ReadByte(), ThemeId = r.ReadInt16() };
                t.Cells = new int[t.Width * t.Height];
                for (int c = 0; c < t.Cells.Length; c++) t.Cells[c] = r.ReadInt16();
                v.Tiers.Add(t);
            }

            int placed = r.ReadInt16();
            for (int i = 0; i < placed; i++)
            {
                v.Placed.Add(new PlacedPanel
                {
                    PanelId = r.ReadInt16(), FoodId = r.ReadByte(), Owner = r.ReadByte(), Tier = r.ReadByte(),
                    X = r.ReadByte(), Y = r.ReadByte(), Rotation = r.ReadByte(), PlacedOnMove = r.ReadInt16(),
                });
            }

            int hand = r.ReadInt16();
            for (int i = 0; i < hand; i++) v.Hand.Add(new HandPanel { PanelId = r.ReadInt16(), FoodId = r.ReadByte() });
            return v;
        }, out view);
    }
}
