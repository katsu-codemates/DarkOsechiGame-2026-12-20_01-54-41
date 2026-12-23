using UnityEngine;

public class TitleSceneManager : MonoBehaviour
{
    public void OnStartButtonClicked()
    {
        // マルチプレイのロビー（部屋を作る/参加する）を開く。
        // ゲームシーンへの移動はホストが「ゲーム開始」したときに全員そろって行う。
        DarkOsechi.DebugUI.LobbyDebugUI.Open();
    }

    public void OnQuitButtonClicked()
    {
        QuitGame();
    }

    void QuitGame()
    {
         #if UNITY_EDITOR
        // Unityエディターでの動作
        UnityEditor.EditorApplication.isPlaying = false;
        #else
        // 実際のゲーム終了処理
        Application.Quit();
        #endif
    }
}
