using NUnit.Framework;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 配信中の在庫補充ポップアップに勇者の HP/MP の数字が被る不具合（Discord #タスク「配信時の勇者のステータス」）。
/// 勇者の StatusCanvas（ScreenSpaceOverlay, sortingOrder 11）は補充ポップアップがいる UICanvas（10）より前に描かれるので、
/// ポップアップを出している間は CharacterView.SetAllOverlayStatusSuppressed で隠す。
/// </summary>
public class CharacterOverlayStatusTests
{
    private const string HeroPrefabPath = "Assets/Battle/Prefabs/Hero.prefab";
    private const int StreamingUiCanvasSortingOrder = 10; // FightScene の UICanvas（RestockQuantityPopup の親）

    private GameObject hero;

    [SetUp]
    public void SetUp()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(HeroPrefabPath);
        Assert.IsNotNull(prefab, HeroPrefabPath + " が見つからない");
        hero = Object.Instantiate(prefab);
    }

    [TearDown]
    public void TearDown()
    {
        if (hero != null) Object.DestroyImmediate(hero);
    }

    private Canvas StatusCanvas()
    {
        foreach (var canvas in hero.GetComponentsInChildren<Canvas>(true))
            if (canvas.renderMode == RenderMode.ScreenSpaceOverlay) return canvas;
        Assert.Fail("Hero.prefab に ScreenSpaceOverlay の Canvas（StatusCanvas）がない");
        return null;
    }

    [Test]
    public void HeroStatusCanvas_IsDrawnAboveStreamingUi()
    {
        // 不具合の前提: 何もしなければ HP/MP は補充ポップアップより前に描かれる
        Assert.Greater(StatusCanvas().sortingOrder, StreamingUiCanvasSortingOrder);
    }

    [Test]
    public void WhilePopupShown_HeroStatusIsHidden_AndComesBackAfter()
    {
        var view = hero.GetComponent<CharacterView>();
        view.SetOverlayStatusVisible(true); // 配信中

        CharacterView.SetAllOverlayStatusSuppressed(true); // 補充ポップアップを開いた
        Assert.IsFalse(StatusCanvas().enabled, "補充ポップアップ中に HP/MP が出ている");

        CharacterView.SetAllOverlayStatusSuppressed(false); // 閉じた
        Assert.IsTrue(StatusCanvas().enabled, "補充ポップアップを閉じても HP/MP が戻らない");
    }

    [Test]
    public void PopupClosedAfterResult_HeroStatusStaysHidden()
    {
        var view = hero.GetComponent<CharacterView>();
        view.SetOverlayStatusVisible(true);
        CharacterView.SetAllOverlayStatusSuppressed(true);

        view.SetOverlayStatusVisible(false); // 補充中に配信が終わってリザルトへ（#131 の隠し）
        CharacterView.SetAllOverlayStatusSuppressed(false); // そのあとポップアップが閉じた

        Assert.IsFalse(StatusCanvas().enabled, "リザルトで HP/MP が再び重ね描きされる");
    }
}
