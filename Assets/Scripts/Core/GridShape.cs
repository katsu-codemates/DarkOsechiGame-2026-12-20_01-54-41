using System;
using System.Collections.Generic;

namespace DarkOsechi.Core
{
    /// <summary>グリッド上のセル座標。x は列、y は行（上から下）。</summary>
    public readonly struct Cell : IEquatable<Cell>
    {
        public readonly int X;
        public readonly int Y;

        public Cell(int x, int y)
        {
            X = x;
            Y = y;
        }

        public bool Equals(Cell other) => X == other.X && Y == other.Y;
        public override bool Equals(object obj) => obj is Cell other && Equals(other);
        public override int GetHashCode() => (X * 397) ^ Y;
        public override string ToString() => $"({X},{Y})";
    }

    /// <summary>
    /// 食材パネルの形（ポリオミノ）。セルは常に左上原点 (0,0) に正規化され、
    /// 行優先（y→x）の順に並ぶ。
    /// </summary>
    public sealed class GridShape
    {
        private readonly Cell[] _cells;

        public IReadOnlyList<Cell> Cells => _cells;
        public int Width { get; }
        public int Height { get; }
        public int Area => _cells.Length;

        private GridShape(Cell[] normalizedCells)
        {
            _cells = normalizedCells;
            int w = 0, h = 0;
            foreach (var c in _cells)
            {
                if (c.X + 1 > w) w = c.X + 1;
                if (c.Y + 1 > h) h = c.Y + 1;
            }
            Width = w;
            Height = h;
        }

        /// <summary>
        /// "#" をセル、"." を空白、"/" を改行とする文字列から形を作る。例: "#./##" は L 字。
        /// </summary>
        public static GridShape Parse(string pattern)
        {
            if (string.IsNullOrEmpty(pattern)) throw new ArgumentException("pattern is empty", nameof(pattern));
            var cells = new List<Cell>();
            var rows = pattern.Split('/');
            for (int y = 0; y < rows.Length; y++)
            {
                for (int x = 0; x < rows[y].Length; x++)
                {
                    char ch = rows[y][x];
                    if (ch == '#') cells.Add(new Cell(x, y));
                    else if (ch != '.') throw new ArgumentException($"invalid char '{ch}' in pattern", nameof(pattern));
                }
            }
            if (cells.Count == 0) throw new ArgumentException("pattern has no cells", nameof(pattern));
            return FromCells(cells);
        }

        public static GridShape FromCells(IEnumerable<Cell> cells)
        {
            var list = new List<Cell>(cells);
            int minX = int.MaxValue, minY = int.MaxValue;
            foreach (var c in list)
            {
                if (c.X < minX) minX = c.X;
                if (c.Y < minY) minY = c.Y;
            }
            var normalized = new Cell[list.Count];
            for (int i = 0; i < list.Count; i++) normalized[i] = new Cell(list[i].X - minX, list[i].Y - minY);
            Array.Sort(normalized, (a, b) => a.Y != b.Y ? a.Y.CompareTo(b.Y) : a.X.CompareTo(b.X));
            return new GridShape(normalized);
        }

        /// <summary>時計回りに 90°×quarterTurns 回転した形を返す（0〜3、範囲外は丸める）。</summary>
        public GridShape Rotated(int quarterTurns)
        {
            int r = ((quarterTurns % 4) + 4) % 4;
            if (r == 0) return this;
            var cells = new Cell[_cells.Length];
            for (int i = 0; i < _cells.Length; i++)
            {
                var c = _cells[i];
                switch (r)
                {
                    case 1: cells[i] = new Cell(-c.Y, c.X); break;   // 90° CW (y 下向き座標系)
                    case 2: cells[i] = new Cell(-c.X, -c.Y); break;
                    default: cells[i] = new Cell(c.Y, -c.X); break;  // 270° CW
                }
            }
            return FromCells(cells);
        }

        public bool SameCellsAs(GridShape other)
        {
            if (other == null || other._cells.Length != _cells.Length) return false;
            for (int i = 0; i < _cells.Length; i++)
            {
                if (!_cells[i].Equals(other._cells[i])) return false;
            }
            return true;
        }

        public override string ToString()
        {
            var sb = new System.Text.StringBuilder();
            for (int y = 0; y < Height; y++)
            {
                if (y > 0) sb.Append('/');
                for (int x = 0; x < Width; x++)
                {
                    bool filled = false;
                    foreach (var c in _cells)
                    {
                        if (c.X == x && c.Y == y) { filled = true; break; }
                    }
                    sb.Append(filled ? '#' : '.');
                }
            }
            return sb.ToString();
        }
    }
}
