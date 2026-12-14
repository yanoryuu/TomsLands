using System.Reflection;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 配信準備（品出し）画面の行き先のダンジョン欄に、アイコンと紹介文が出る。
/// 以前は名前・レベル・弱点の欄しか無く、情報を買ってあってもアイコンと紹介文が出なかった。
/// </summary>
public class StreamingSettingDungeonInfoTests
{
    private const string FightScenePath = "Assets/Scene/FightScene.unity";

    [Test]
    public void FightScene_StreamingSettingView_HasDungeonIconAndDescriptionWired()
    {
        var scene = EditorSceneManager.OpenScene(FightScenePath, OpenSceneMode.Additive);
        try
        {
            StreamingSettingView view = null;
            foreach (var root in scene.GetRootGameObjects())
            {
                view = root.GetComponentInChildren<StreamingSettingView>(true);
                if (view != null) break;
            }
            Assert.IsNotNull(view, "FightScene に StreamingSettingView が無い");

            var so = new SerializedObject(view);
            var icon = so.FindProperty("dungeonIconImage");
            var description = so.FindProperty("dungeonDescriptionText");
            Assert.IsNotNull(icon, "StreamingSettingView にダンジョンのアイコン欄が無い");
            Assert.IsNotNull(description, "StreamingSettingView にダンジョンの紹介文の欄が無い");
            Assert.IsNotNull(icon.objectReferenceValue, "ダンジョンのアイコン欄がシーンで配線されていない");
            Assert.IsNotNull(description.objectReferenceValue, "ダンジョンの紹介文の欄がシーンで配線されていない");
        }
        finally
        {
            EditorSceneManager.CloseScene(scene, true);
        }
    }

    [Test]
    public void ShowDungeonInfo_SetsIconAndDescription()
    {
        var go = new GameObject("StreamingSettingViewTest");
        try
        {
            var view = go.AddComponent<StreamingSettingView>();
            var iconImage = new GameObject("Icon").AddComponent<Image>();
            var descText = new GameObject("Desc").AddComponent<TextMeshProUGUI>();
            iconImage.transform.SetParent(go.transform);
            descText.transform.SetParent(go.transform);
            SetField(view, "dungeonIconImage", iconImage);
            SetField(view, "dungeonDescriptionText", descText);

            var sprite = Sprite.Create(Texture2D.whiteTexture, new Rect(0, 0, 4, 4), Vector2.one * 0.5f);
            view.ShowDungeonInfo("忘却の霊廟", "1", "火", sprite, "紹介文です");
            Assert.AreSame(sprite, iconImage.sprite);
            Assert.IsTrue(iconImage.enabled, "アイコンがあれば出す");
            Assert.AreEqual("紹介文です", descText.text);

            view.ShowDungeonInfo("—", "？", "？", null, "？？？");
            Assert.IsFalse(iconImage.enabled, "アイコンが無ければ枠ごと消す（白い四角を出さない）");
            Assert.AreEqual("？？？", descText.text);
        }
        finally
        {
            Object.DestroyImmediate(go);
        }
    }

    private static void SetField(object target, string name, object value)
    {
        var field = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(field, $"StreamingSettingView.{name} が無い");
        field.SetValue(target, value);
    }
}
