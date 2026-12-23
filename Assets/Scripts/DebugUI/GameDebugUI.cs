using DarkOsechi.Core;
using DarkOsechi.Network;
using UnityEngine;
using UnitySceneManager = UnityEngine.SceneManagement.SceneManager;

namespace DarkOsechi.DebugUI
{
    /// <summary>
    /// ゲームシーン上の仮プレイ画面。受け取った <see cref="PlayerView"/> を描くだけで、
    /// 操作は <see cref="OsechiNetwork.RequestPlace"/> でホストに送る（判定はホスト側）。
    ///
    /// 操作: 右の手札からパネルを選ぶ → R キー / 回転ボタンで向きを変える → 段のマスをクリックで配置
    /// （クリックしたマスがパネルの左上になる）。
    /// </summary>
    public sealed class GameDebugUI : MonoBehaviour
    {
        private const float CellSize = 34f;
        private const float TierGap = 18f;

        private int _selectedPanel = -1;
        private int _rotation;
        private Vector2 _handScroll;
        private Vector2 _noticeScroll;
        private int _lastNoticeCount;

        private static OsechiNetwork Net => OsechiNetwork.Instance;

        private PlayerView View => Net != null ? Net.Client.View : null;

        private bool ShouldShow =>
            Net != null && View != null && UnitySceneManager.GetActiveScene().name == OsechiNetwork.GameSceneName;

        private void OnGUI()
        {
            if (!ShouldShow) return;
            var view = View;
            DebugGui.Begin();

            // 新 Input System のみの設定でも動くよう、キー入力は IMGUI のイベントで拾う
            HandleKeys(view);
            if (_selectedPanel >= 0 && view.Hand.Find(h => h.PanelId == _selectedPanel) == null) _selectedPanel = -1;

            float vw = DebugGui.VirtualWidth, vh = DebugGui.VirtualHeight;

            // 左: プレイヤーと手番・お知らせ
            GUILayout.BeginArea(new Rect(10, 10, 240, vh - 20), GUI.skin.box);
            DrawPlayers(view);
            GUILayout.EndArea();

            // 右: 手札
            GUILayout.BeginArea(new Rect(vw - 250, 10, 240, vh - 20), GUI.skin.box);
            DrawHand(view);
            GUILayout.EndArea();

            // 中央: 3 段のおせち
            float centerLeft = 260f, centerWidth = vw - 520f;
            DrawTiers(view, new Rect(centerLeft, 10, centerWidth, vh - 20));
        }

        private void HandleKeys(PlayerView view)
        {
            var e = Event.current;
            if (e.type != EventType.KeyDown) return;
            if (e.keyCode == KeyCode.R && view.AllowRotation)
            {
                _rotation = (_rotation + 1) % 4;
                e.Use();
            }
            else if (e.keyCode == KeyCode.Escape)
            {
                _selectedPanel = -1;
                e.Use();
            }
        }

        // ------------------------------------------------------------ 左パネル

        private void DrawPlayers(PlayerView view)
        {
            GUILayout.Label("<b>プレイヤー</b>", Rich(16));
            for (int i = 0; i < view.Players.Count; i++)
            {
                var p = view.Players[i];
                string turn = view.Phase == GamePhase.Placing && view.CurrentPlayer == i ? "▶ " : "　";
                string you = i == view.YourIndex ? "（あなた）" : "";
                string dc = p.Connected ? "" : " <color=#ff8888>切断</color>";
                GUILayout.Label($"{turn}{i + 1}. {p.Name}{you}  残り{p.HandCount}枚{dc}", Rich(14));
            }

            GUILayout.Space(8);
            if (view.Phase == GamePhase.Placing)
            {
                string msg = view.IsYourTurn
                    ? "<color=#ffe066><b>あなたの番です</b></color>"
                    : $"{view.Players[view.CurrentPlayer].Name} さんの番";
                GUILayout.Label(msg, Rich(16));
            }
            else
            {
                DrawResult(view);
            }

            GUILayout.Space(8);
            GUILayout.Label("<b>ログ</b>", Rich(14));
            var notices = Net.Client.Notices;
            if (notices.Count != _lastNoticeCount)
            {
                _lastNoticeCount = notices.Count;
                _noticeScroll.y = float.MaxValue; // 新着で一番下へ
            }
            _noticeScroll = GUILayout.BeginScrollView(_noticeScroll);
            foreach (var n in notices) GUILayout.Label("<size=12>" + n + "</size>", Rich(12));
            GUILayout.EndScrollView();

            if (GUILayout.Button(Net.IsHost ? "ゲームを終了して解散" : "退出する")) Net.Stop();
        }

        private void DrawResult(PlayerView view)
        {
            bool allComplete = view.Tiers.TrueForAll(t => t.IsComplete);
            GUILayout.Label(allComplete
                ? "<b>全段完成！</b>\n（お題を知らない人の投票は未実装）"
                : "<b>配置終了</b>\nおせちが完成しなかったので全員の負け…", Rich(15));

            // 終了後は全員のお題を公開…はせず、投票フェーズ実装時に扱う。
            if (Net.IsHost)
            {
                if (GUILayout.Button("ロビーに戻る", GUILayout.Height(32))) Net.HostReturnToLobby();
            }
            else
            {
                GUILayout.Label("ホストがロビーに戻すのを待っています", Rich(12));
            }
        }

        // ------------------------------------------------------------ 右パネル

        private void DrawHand(PlayerView view)
        {
            GUILayout.Label($"<b>手札（{view.Hand.Count}枚）</b>", Rich(16));
            if (view.AllowRotation)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label($"向き: {_rotation * 90}°", GUILayout.Width(90));
                if (GUILayout.Button("回転 (R)")) _rotation = (_rotation + 1) % 4;
                GUILayout.EndHorizontal();
            }

            _handScroll = GUILayout.BeginScrollView(_handScroll);
            foreach (var h in view.Hand)
            {
                var food = Catalog.GetFood(h.FoodId);
                bool selected = h.PanelId == _selectedPanel;
                var prev = GUI.backgroundColor;
                GUI.backgroundColor = selected ? Color.yellow : DebugGui.FoodColor(h.FoodId);
                GUILayout.BeginVertical(GUI.skin.box);
                if (GUILayout.Button($"{food.Name}（{food.Shape.Area}マス）"))
                {
                    _selectedPanel = selected ? -1 : h.PanelId;
                }
                GUI.backgroundColor = prev;
                DrawShapePreview(food.Shape.Rotated(selected ? _rotation : 0), DebugGui.FoodColor(h.FoodId));
                GUILayout.EndVertical();
            }
            GUILayout.EndScrollView();
            GUILayout.Label("<size=12>手札を選び、段のマスをクリックで配置（クリックしたマスが左上）。Esc で選択解除。</size>", Rich(12));
        }

        private static void DrawShapePreview(GridShape shape, Color color)
        {
            const float s = 12f;
            var r = GUILayoutUtility.GetRect(shape.Width * s, shape.Height * s, GUILayout.ExpandWidth(false));
            if (Event.current.type != EventType.Repaint) return;
            foreach (var c in shape.Cells)
            {
                DrawRect(new Rect(r.x + c.X * s, r.y + c.Y * s, s - 1, s - 1), color);
            }
        }

        // ------------------------------------------------------------ 中央（おせち）

        private void DrawTiers(PlayerView view, Rect area)
        {
            float y = area.y;
            var mouse = Event.current.mousePosition;
            var selected = _selectedPanel >= 0 ? view.Hand.Find(h => h.PanelId == _selectedPanel) : null;

            for (int t = 0; t < view.Tiers.Count; t++)
            {
                var tier = view.Tiers[t];
                float gridW = tier.Width * CellSize, gridH = tier.Height * CellSize;
                float x = area.x + (area.width - gridW) / 2f;

                string theme = tier.ThemeId == PlayerView.ThemeHidden
                    ? "<color=#ff9999>？？？（あなたはこの段のお題を知りません）</color>"
                    : $"<color=#ffe066>{Catalog.GetTheme(tier.ThemeId)}</color>";
                string done = tier.IsComplete ? " <color=#88ff88>完成！</color>" : "";
                GUI.Label(new Rect(area.x, y, area.width, 22), $"<b>{t + 1}段目</b>　お題: {theme}{done}", Rich(15));
                y += 24;

                var grid = new Rect(x, y, gridW, gridH);
                DrawRect(new Rect(grid.x - 3, grid.y - 3, grid.width + 6, grid.height + 6), new Color(0.25f, 0.05f, 0.05f));

                // マス
                for (int cy = 0; cy < tier.Height; cy++)
                for (int cx = 0; cx < tier.Width; cx++)
                {
                    var cell = new Rect(grid.x + cx * CellSize, grid.y + cy * CellSize, CellSize - 2, CellSize - 2);
                    int panelId = tier.Get(cx, cy);
                    if (panelId == TierBoard.Empty)
                    {
                        DrawRect(cell, new Color(0.12f, 0.1f, 0.1f));
                    }
                    else
                    {
                        var placed = view.FindPlaced(panelId);
                        int foodId = placed != null ? placed.FoodId : 0;
                        DrawRect(cell, DebugGui.FoodColor(foodId));
                        // パネルの左上マスに名前の頭文字
                        if (placed != null && IsPanelOrigin(tier, cx, cy, panelId))
                        {
                            GUI.Label(cell, "<color=#000000>" + Catalog.GetFood(foodId).Name.Substring(0, 1) + "</color>", Rich(13));
                        }
                    }
                }

                // 配置プレビューとクリック
                if (selected != null && view.IsYourTurn && grid.Contains(mouse))
                {
                    int hx = Mathf.FloorToInt((mouse.x - grid.x) / CellSize);
                    int hy = Mathf.FloorToInt((mouse.y - grid.y) / CellSize);
                    int rot = view.AllowRotation ? _rotation : 0;
                    bool fits = view.Fits(selected.FoodId, t, hx, hy, rot);
                    var color = fits ? new Color(0.4f, 1f, 0.4f, 0.6f) : new Color(1f, 0.3f, 0.3f, 0.6f);
                    foreach (var c in Catalog.GetFood(selected.FoodId).Shape.Rotated(rot).Cells)
                    {
                        int px = hx + c.X, py = hy + c.Y;
                        if (px < 0 || py < 0 || px >= tier.Width || py >= tier.Height) continue;
                        DrawRect(new Rect(grid.x + px * CellSize, grid.y + py * CellSize, CellSize - 2, CellSize - 2), color);
                    }

                    var e = Event.current;
                    if (e.type == EventType.MouseDown && e.button == 0)
                    {
                        if (fits)
                        {
                            Net.RequestPlace(new Placement(selected.PanelId, t, hx, hy, rot));
                            _selectedPanel = -1;
                        }
                        e.Use();
                    }
                }

                y += gridH + TierGap;
            }
        }

        private static bool IsPanelOrigin(PlayerView.TierInfo tier, int x, int y, int panelId)
        {
            // 行優先で最初に現れるマスをパネルの代表マスとする
            for (int yy = 0; yy <= y; yy++)
            for (int xx = 0; xx < tier.Width; xx++)
            {
                if (yy == y && xx > x) return false;
                if (tier.Get(xx, yy) == panelId) return xx == x && yy == y;
            }
            return false;
        }

        // ------------------------------------------------------------ 描画補助

        private static void DrawRect(Rect r, Color c)
        {
            if (Event.current.type != EventType.Repaint) return;
            var prev = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = prev;
        }

        private static GUIStyle Rich(int size) =>
            new GUIStyle(GUI.skin.label) { richText = true, fontSize = size, wordWrap = true };
    }
}
