using UnityEngine;

namespace DarkOsechi.DebugUI
{
    /// <summary>
    /// 仮 UI（IMGUI）共通の設定。本番 UI（uGUI/UI Toolkit）ができたら DebugUI フォルダごと差し替える想定。
    /// </summary>
    internal static class DebugGui
    {
        public const float ReferenceHeight = 720f;

        private static Font _font;
        private static bool _fontTried;

        public static float Scale => Mathf.Max(0.5f, Screen.height / ReferenceHeight);
        public static float VirtualWidth => Screen.width / Scale;
        public static float VirtualHeight => Screen.height / Scale;

        /// <summary>OnGUI の最初に呼ぶ。解像度に合わせて拡大し、日本語フォントを設定する。</summary>
        public static void Begin()
        {
            GUI.matrix = Matrix4x4.Scale(new Vector3(Scale, Scale, 1f));
            if (!_fontTried)
            {
                _fontTried = true;
                try
                {
                    _font = Font.CreateDynamicFontFromOSFont(
                        new[] { "Meiryo", "Yu Gothic UI", "Yu Gothic", "Hiragino Sans", "Hiragino Kaku Gothic ProN", "Noto Sans CJK JP", "Noto Sans JP", "MS Gothic" },
                        16);
                }
                catch (System.Exception)
                {
                    _font = null;
                }
            }
            if (_font != null) GUI.skin.font = _font;
            GUI.skin.label.wordWrap = true;
        }

        public static Color FoodColor(int foodId)
        {
            // 食材ごとに見分けやすい色（仮）
            float h = (foodId * 0.618034f) % 1f;
            return Color.HSVToRGB(h, 0.45f, 1f);
        }
    }
}
