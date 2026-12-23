using System;
using System.Collections.Generic;

namespace DarkOsechi.Core
{
    /// <summary>
    /// 新しいゲームを作る。各段を食材パネルでランダムに敷き詰めてからパネルを配るので、
    /// 「ピッタリ埋める解」が必ず1つは存在する。
    /// </summary>
    public static class GameSetup
    {
        public static OsechiGame Create(GameConfig config, IReadOnlyList<string> playerNames, Random rng, int firstPlayer = -1)
        {
            if (config == null) throw new ArgumentNullException(nameof(config));
            if (playerNames == null || playerNames.Count == 0) throw new ArgumentException("no players", nameof(playerNames));
            if (rng == null) throw new ArgumentNullException(nameof(rng));

            int playerCount = playerNames.Count;
            var tiers = new TierBoard[config.TierCount];
            var foodIds = new List<int>();

            // お題は段ごとに重複なし。知らない人は段ごとに独立に抽選（全段同じ人になることもある）。
            var themeOrder = Shuffled(Range(Catalog.Themes.Count), rng);
            for (int t = 0; t < tiers.Length; t++)
            {
                tiers[t] = new TierBoard(config.BoardWidth, config.BoardHeight)
                {
                    ThemeId = themeOrder[t % themeOrder.Count],
                    UnknowingPlayer = rng.Next(playerCount),
                };
                foodIds.AddRange(GenerateTiling(config.BoardWidth, config.BoardHeight, rng));
            }

            for (int i = 0; i < config.ExtraPanels; i++)
            {
                foodIds.Add(PickWeighted(Catalog.Foods, rng).Id);
            }

            Shuffle(foodIds, rng);
            var panels = new List<PanelInstance>(foodIds.Count);
            int dealStart = rng.Next(playerCount);
            for (int i = 0; i < foodIds.Count; i++)
            {
                panels.Add(new PanelInstance
                {
                    Id = i,
                    FoodId = foodIds[i],
                    Owner = (dealStart + i) % playerCount,
                });
            }

            var names = new string[playerCount];
            for (int i = 0; i < playerCount; i++) names[i] = playerNames[i];

            int first = firstPlayer >= 0 && firstPlayer < playerCount ? firstPlayer : rng.Next(playerCount);
            var game = new OsechiGame(config, names, tiers, panels, first);
            game.EnsureCurrentPlayerCanMove();
            return game;
        }

        /// <summary>
        /// width×height の盤面を食材の形で敷き詰め、使った食材 ID を返す。
        /// 行優先で最初の空きマスを必ず覆う置き方を重み付きで選ぶ。1マスの食材が必ず置けるので失敗しない。
        /// </summary>
        public static List<int> GenerateTiling(int width, int height, Random rng)
        {
            var filled = new bool[width, height];
            var result = new List<int>();
            var candidates = new List<(FoodDef food, GridShape shape, int ox, int oy)>();

            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                if (filled[x, y]) continue;

                candidates.Clear();
                foreach (var food in Catalog.Foods)
                {
                    if (food.GenerationWeight <= 0) continue;
                    var seen = new List<GridShape>(4);
                    for (int r = 0; r < 4; r++)
                    {
                        var shape = food.Shape.Rotated(r);
                        bool dup = false;
                        foreach (var s in seen) if (s.SameCellsAs(shape)) { dup = true; break; }
                        if (dup) continue;
                        seen.Add(shape);

                        // 形の「行優先で最初のセル」を (x,y) に合わせる。
                        var anchor = shape.Cells[0];
                        int ox = x - anchor.X, oy = y - anchor.Y;
                        if (Fits(filled, width, height, shape, ox, oy)) candidates.Add((food, shape, ox, oy));
                    }
                }

                if (candidates.Count == 0) throw new InvalidOperationException("タイル生成に失敗しました（1マスの食材がカタログにありません）");

                int total = 0;
                foreach (var c in candidates) total += c.food.GenerationWeight;
                int roll = rng.Next(total);
                var chosen = candidates[candidates.Count - 1];
                foreach (var c in candidates)
                {
                    roll -= c.food.GenerationWeight;
                    if (roll < 0) { chosen = c; break; }
                }

                foreach (var cell in chosen.shape.Cells) filled[chosen.ox + cell.X, chosen.oy + cell.Y] = true;
                result.Add(chosen.food.Id);
            }
            return result;
        }

        private static bool Fits(bool[,] filled, int width, int height, GridShape shape, int ox, int oy)
        {
            foreach (var c in shape.Cells)
            {
                int cx = ox + c.X, cy = oy + c.Y;
                if (cx < 0 || cy < 0 || cx >= width || cy >= height || filled[cx, cy]) return false;
            }
            return true;
        }

        private static FoodDef PickWeighted(IReadOnlyList<FoodDef> foods, Random rng)
        {
            int total = 0;
            foreach (var f in foods) total += Math.Max(0, f.GenerationWeight);
            int roll = rng.Next(total);
            foreach (var f in foods)
            {
                roll -= Math.Max(0, f.GenerationWeight);
                if (roll < 0) return f;
            }
            return foods[foods.Count - 1];
        }

        private static List<int> Range(int n)
        {
            var list = new List<int>(n);
            for (int i = 0; i < n; i++) list.Add(i);
            return list;
        }

        private static List<int> Shuffled(List<int> list, Random rng)
        {
            Shuffle(list, rng);
            return list;
        }

        private static void Shuffle<T>(IList<T> list, Random rng)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                (list[i], list[j]) = (list[j], list[i]);
            }
        }
    }
}
