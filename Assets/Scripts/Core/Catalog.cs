using System.Collections.Generic;

namespace DarkOsechi.Core
{
    /// <summary>食材パネルの種類。</summary>
    public sealed class FoodDef
    {
        public int Id { get; }
        public string Name { get; }
        public GridShape Shape { get; }

        /// <summary>配布用の盤面生成で選ばれやすさ。0 なら生成には使わない。</summary>
        public int GenerationWeight { get; }

        public FoodDef(int id, string name, string pattern, int generationWeight)
        {
            Id = id;
            Name = name;
            Shape = GridShape.Parse(pattern);
            GenerationWeight = generationWeight;
        }
    }

    /// <summary>
    /// 食材とお題のマスターデータ。通信では ID だけを送るため、
    /// 全クライアントで同じ並び・同じ ID である必要がある（変更時は Protocol.Version を上げる）。
    /// </summary>
    public static class Catalog
    {
        // 仮データ。大きさはルール文の「黒豆・なますは細かい、エビ・ローストビーフは大きい」に合わせている。
        private static readonly FoodDef[] FoodList =
        {
            new FoodDef(0, "黒豆", "#", 1),
            new FoodDef(1, "田作り", "#", 1),
            new FoodDef(2, "なます", "##", 2),
            new FoodDef(3, "数の子", "##", 2),
            new FoodDef(4, "紅白かまぼこ", "###", 4),
            new FoodDef(5, "栗きんとん", "#./##", 3),
            new FoodDef(6, "伊達巻", "##/##", 8),
            new FoodDef(7, "昆布巻き", "####", 5),
            new FoodDef(8, "海老", "#./#./##", 6),
            new FoodDef(9, "煮しめ", "###/.#.", 5),
            new FoodDef(10, "ぶりの照り焼き", "##./.##", 6),
            new FoodDef(11, "ローストビーフ", "###/###", 12),
        };

        private static readonly string[] ThemeList =
        {
            "長寿", "子孫繁栄", "金運", "五穀豊穣", "立身出世", "無病息災", "家内安全", "紅白でめでたく",
        };

        public static IReadOnlyList<FoodDef> Foods => FoodList;
        public static IReadOnlyList<string> Themes => ThemeList;

        public static FoodDef GetFood(int id) => FoodList[id];
        public static string GetTheme(int id) => ThemeList[id];
    }
}
