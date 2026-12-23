using System;
using System.Collections.Generic;

namespace DarkOsechi.Core
{
    public enum GamePhase : byte
    {
        /// <summary>食材パネルを順番に置いている。</summary>
        Placing = 0,
        /// <summary>配置フェーズ終了（パネル切れ or 誰も置けない）。投票は未実装。</summary>
        PlacementFinished = 1,
    }

    public sealed class GameConfig
    {
        public int TierCount = 3;
        public int BoardWidth = 5;
        public int BoardHeight = 5;
        public int MinPlayers = 3;
        public int MaxPlayers = 6;

        /// <summary>完成に不要な「余りパネル」の枚数。</summary>
        public int ExtraPanels = 0;

        /// <summary>パネルの回転を許可するか。</summary>
        public bool AllowRotation = true;
    }

    public sealed class PanelInstance
    {
        public int Id;
        public int FoodId;
        public int Owner;
        public bool IsPlaced;
        public int Tier = -1;
        public int X;
        public int Y;
        public int Rotation;
        /// <summary>何手目に置かれたか（1 始まり、未配置は 0）。</summary>
        public int PlacedOnMove;

        public FoodDef Food => Catalog.GetFood(FoodId);
    }

    public sealed class TierBoard
    {
        public const int Empty = -1;

        public int Width { get; }
        public int Height { get; }
        public int ThemeId { get; internal set; }
        /// <summary>この段のお題を知らないプレイヤー（サーバーのみが知る）。</summary>
        public int UnknowingPlayer { get; internal set; }

        private readonly int[] _cells;

        public TierBoard(int width, int height)
        {
            Width = width;
            Height = height;
            _cells = new int[width * height];
            for (int i = 0; i < _cells.Length; i++) _cells[i] = Empty;
        }

        public bool InBounds(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;
        public int Get(int x, int y) => _cells[y * Width + x];
        internal void Set(int x, int y, int panelId) => _cells[y * Width + x] = panelId;

        public bool IsComplete
        {
            get
            {
                foreach (var c in _cells) if (c == Empty) return false;
                return true;
            }
        }

        public int EmptyCount
        {
            get
            {
                int n = 0;
                foreach (var c in _cells) if (c == Empty) n++;
                return n;
            }
        }
    }

    public readonly struct Placement
    {
        public readonly int PanelId;
        public readonly int Tier;
        public readonly int X;
        public readonly int Y;
        public readonly int Rotation;

        public Placement(int panelId, int tier, int x, int y, int rotation)
        {
            PanelId = panelId;
            Tier = tier;
            X = x;
            Y = y;
            Rotation = rotation;
        }
    }

    public enum PlaceError
    {
        None,
        GameNotInPlacing,
        NotYourTurn,
        UnknownPanel,
        NotYourPanel,
        AlreadyPlaced,
        InvalidTier,
        RotationNotAllowed,
        OutOfBounds,
        Overlap,
    }

    /// <summary>
    /// 闇おせちの配置フェーズの状態とルール。サーバー（ホスト）だけが持つ「正」の状態。
    /// Unity に依存しないので単体テスト可能。
    /// </summary>
    public sealed class OsechiGame
    {
        public GameConfig Config { get; }
        public IReadOnlyList<string> PlayerNames => _playerNames;
        public int PlayerCount => _playerNames.Length;
        public IReadOnlyList<TierBoard> Tiers => _tiers;
        public IReadOnlyList<PanelInstance> Panels => _panels;
        public GamePhase Phase { get; private set; }
        public int CurrentPlayer { get; private set; }
        /// <summary>置かれたパネルの累計数。</summary>
        public int MoveCount { get; private set; }

        private readonly string[] _playerNames;
        private readonly bool[] _connected;
        private readonly TierBoard[] _tiers;
        private readonly List<PanelInstance> _panels;

        /// <summary>手番が自動でスキップされた（置ける場所がない / 切断中）ときに通知される。</summary>
        public event Action<int> PlayerSkipped;

        internal OsechiGame(GameConfig config, string[] playerNames, TierBoard[] tiers, List<PanelInstance> panels, int firstPlayer)
        {
            Config = config;
            _playerNames = playerNames;
            _connected = new bool[playerNames.Length];
            for (int i = 0; i < _connected.Length; i++) _connected[i] = true;
            _tiers = tiers;
            _panels = panels;
            Phase = GamePhase.Placing;
            CurrentPlayer = firstPlayer;
        }

        public bool IsConnected(int player) => _connected[player];

        public PanelInstance GetPanel(int panelId)
        {
            if (panelId < 0 || panelId >= _panels.Count) return null;
            return _panels[panelId];
        }

        public IEnumerable<PanelInstance> HandOf(int player)
        {
            foreach (var p in _panels)
            {
                if (p.Owner == player && !p.IsPlaced) yield return p;
            }
        }

        public int HandCount(int player)
        {
            int n = 0;
            foreach (var p in _panels) if (p.Owner == player && !p.IsPlaced) n++;
            return n;
        }

        public bool AllTiersComplete
        {
            get
            {
                foreach (var t in _tiers) if (!t.IsComplete) return false;
                return true;
            }
        }

        /// <summary>盤面上の形として置けるか（手番やパネル所有は見ない）。</summary>
        public bool FitsOnBoard(int foodId, int tier, int x, int y, int rotation)
        {
            if (tier < 0 || tier >= _tiers.Length) return false;
            var board = _tiers[tier];
            var shape = Catalog.GetFood(foodId).Shape.Rotated(rotation);
            foreach (var c in shape.Cells)
            {
                int cx = x + c.X, cy = y + c.Y;
                if (!board.InBounds(cx, cy) || board.Get(cx, cy) != TierBoard.Empty) return false;
            }
            return true;
        }

        public PlaceError Validate(int player, Placement p)
        {
            if (Phase != GamePhase.Placing) return PlaceError.GameNotInPlacing;
            if (player != CurrentPlayer) return PlaceError.NotYourTurn;
            var panel = GetPanel(p.PanelId);
            if (panel == null) return PlaceError.UnknownPanel;
            if (panel.Owner != player) return PlaceError.NotYourPanel;
            if (panel.IsPlaced) return PlaceError.AlreadyPlaced;
            if (p.Tier < 0 || p.Tier >= _tiers.Length) return PlaceError.InvalidTier;
            if (!Config.AllowRotation && p.Rotation != 0) return PlaceError.RotationNotAllowed;
            if (p.Rotation < 0 || p.Rotation > 3) return PlaceError.RotationNotAllowed;

            var board = _tiers[p.Tier];
            var shape = panel.Food.Shape.Rotated(p.Rotation);
            foreach (var c in shape.Cells)
            {
                int cx = p.X + c.X, cy = p.Y + c.Y;
                if (!board.InBounds(cx, cy)) return PlaceError.OutOfBounds;
                if (board.Get(cx, cy) != TierBoard.Empty) return PlaceError.Overlap;
            }
            return PlaceError.None;
        }

        /// <summary>配置を試みる。成功したら手番を進める（置けない人は自動スキップ）。</summary>
        public PlaceError TryPlace(int player, Placement p)
        {
            var err = Validate(player, p);
            if (err != PlaceError.None) return err;

            var panel = _panels[p.PanelId];
            var board = _tiers[p.Tier];
            foreach (var c in panel.Food.Shape.Rotated(p.Rotation).Cells)
            {
                board.Set(p.X + c.X, p.Y + c.Y, panel.Id);
            }
            panel.IsPlaced = true;
            panel.Tier = p.Tier;
            panel.X = p.X;
            panel.Y = p.Y;
            panel.Rotation = p.Rotation;
            MoveCount++;
            panel.PlacedOnMove = MoveCount;

            AdvanceTurn();
            return PlaceError.None;
        }

        /// <summary>そのプレイヤーが手持ちのどれかをどこかに置けるか。</summary>
        public bool HasAnyLegalMove(int player)
        {
            if (Phase != GamePhase.Placing) return false;
            int rotations = Config.AllowRotation ? 4 : 1;
            foreach (var panel in HandOf(player))
            {
                for (int r = 0; r < rotations; r++)
                {
                    var shape = panel.Food.Shape.Rotated(r);
                    for (int t = 0; t < _tiers.Length; t++)
                    {
                        var b = _tiers[t];
                        for (int y = 0; y + shape.Height <= b.Height; y++)
                        for (int x = 0; x + shape.Width <= b.Width; x++)
                        {
                            if (FitsOnBoard(panel.FoodId, t, x, y, r)) return true;
                        }
                    }
                }
            }
            return false;
        }

        /// <summary>切断・再接続の反映。手番の人が切断したら次へ回す。</summary>
        public void SetConnected(int player, bool connected)
        {
            if (player < 0 || player >= _connected.Length) return;
            _connected[player] = connected;
            if (!connected && Phase == GamePhase.Placing && CurrentPlayer == player)
            {
                AdvanceTurn();
            }
        }

        /// <summary>
        /// 時計回り（プレイヤー番号順）に次の「置ける人」へ手番を渡す。
        /// 誰も置けなければ配置フェーズ終了。
        /// </summary>
        private void AdvanceTurn()
        {
            for (int step = 1; step <= PlayerCount; step++)
            {
                int candidate = (CurrentPlayer + step) % PlayerCount;
                if (_connected[candidate] && HasAnyLegalMove(candidate))
                {
                    // step 1 は通常の手番移動。それ以外は飛ばされた人がいる。
                    for (int s = 1; s < step; s++) PlayerSkipped?.Invoke((CurrentPlayer + s) % PlayerCount);
                    CurrentPlayer = candidate;
                    return;
                }
            }
            Phase = GamePhase.PlacementFinished;
        }

        /// <summary>開始直後、一番手が置けない場合などに使う。置ける人がいなければ終了にする。</summary>
        internal void EnsureCurrentPlayerCanMove()
        {
            if (Phase != GamePhase.Placing) return;
            if (_connected[CurrentPlayer] && HasAnyLegalMove(CurrentPlayer)) return;
            AdvanceTurn();
        }
    }
}
