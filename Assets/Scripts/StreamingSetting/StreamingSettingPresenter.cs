using R3;
using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using UnityEngine;

public class StreamingSettingPresenter : IDisposable
{
    private readonly StreamingSettingModel _model;
    private readonly StreamingSettingView  _view;
    private readonly ItemModel             _itemModel;
    private readonly BattleInputData       _battleInputData;
    private readonly IDungeonCatalog       _dungeonCatalog;
    private readonly PopUpManager          _popUpManager;
    private readonly CompositeDisposable   _d = new();

    /// <summary>
    /// 確定ボタンが押された時に完了する UniTaskCompletionSource。
    /// BattleSceneStarter から await して品出し確定を待つ。
    /// </summary>
    private UniTaskCompletionSource _confirmTcs;

    public StreamingSettingPresenter(
        StreamingSettingModel model,
        StreamingSettingView  view,
        ItemModel             itemModel,
        BattleInputData       battleInputData,
        IDungeonCatalog       dungeonCatalog,
        PopUpManager          popUpManager)
    {
        _model           = model;
        _view            = view;
        _itemModel       = itemModel;
        _battleInputData = battleInputData;
        _dungeonCatalog  = dungeonCatalog;
        _popUpManager    = popUpManager;
    }

    /// <summary>
    /// 品出し設定画面を表示し、確定ボタンが押されるまで待機する。
    /// パネルの表示/非表示は BattlePanelManager が管理するため、ここでは制御しない。
    /// 戻り値: 選択されたアイテムの辞書 (itemId → quantity)
    /// </summary>
    public async UniTask<IReadOnlyDictionary<string, int>> RunAsync()
    {
        _confirmTcs = new UniTaskCompletionSource();

        Bind();
        Entry();

        // 確定ボタンが押されるまで待機
        await _confirmTcs.Task;

        return _model.Selected;
    }

    private void Bind()
    {
        _d.Clear();

        // 1) ロードして在庫切れアイテムを除外し、左パネルに再表示
        _model.LoadData();
        _model.CleanupUnavailableItems(_itemModel);
        _view.PopulateSelected(_model.Selected, _itemModel);

        // 2) 利用可能アイテム一覧（所持数0のアイテムはView側でフィルタ）
        _view.PopulateAvailable(_itemModel.RuntimeItems, BuildMatchupResolver());

        // 3) 選択
        _view.OnItemSelected
            .Subscribe(id => HandleSelected(id))
            .AddTo(_d);

        // 4) 解除
        _view.OnItemDeselected
            .Subscribe(id => HandleDeselected(id))
            .AddTo(_d);

        // 5) 数量変更
        _view.OnQuantityChanged
            .Subscribe(tuple => { _model.SetQuantity(tuple.id, tuple.qty); _model.SaveData(); })
            .AddTo(_d);

        // 6) 確定ボタン → UniTaskCompletionSource を完了
        _view.OnConfirmClicked
            .Subscribe(_ => HandleConfirm())
            .AddTo(_d);

        // ④ 前回と同じで確定（保存済み選択をそのまま確定）
        _view.OnQuickConfirmClicked
            .Subscribe(_ => HandleConfirm())
            .AddTo(_d);

        _view.OnAutoSelectClicked
            .Subscribe(_ => HandleAutoSelect())
            .AddTo(_d);

        // 前回構成の件数をボタンラベルに反映
        _view.SetQuickConfirmLabel(_model.Selected.Count);
    }

    private void Entry()
    {
        // StreamingSetting画面に遷移した時にデータを再ロードして表示を更新
        _model.LoadData();
        _model.CleanupUnavailableItems(_itemModel);
        _view.PopulateSelected(_model.Selected, _itemModel);
        _view.PopulateAvailable(_itemModel.RuntimeItems, BuildMatchupResolver());
        ShowDungeonInfo();
    }

    /// <summary>
    /// 行き先のダンジョン欄。名前とアイコンはいつでも出し、レベル・弱点・紹介文は情報を買ってあるときだけ出す
    /// （情報屋の地図・地図の名札と同じ開示ルール）。
    /// </summary>
    private void ShowDungeonInfo()
    {
        var dungeon = _battleInputData != null ? _dungeonCatalog?.GetDungeon(_battleInputData.DungeonKey) : null;
        if (dungeon == null)
        {
            _view.ShowDungeonInfo("—", "？", "？", null, "？？？");
            return;
        }

        bool purchased = TryGetPurchasedDungeonInfo(out _);
        _view.ShowDungeonInfo(
            dungeon.dungeonName,
            purchased ? (_battleInputData.DungeonLevel <= DungeonLevels.Unfunded ? "0（未出資）" : _battleInputData.DungeonLevel.ToString()) : "？", // 見出し「レベル：」はシーン側にある
            purchased ? ItemAttributeText.ToJapanese(dungeon.requiredAttribute) : "？",
            dungeon.dungeonIcon,
            purchased ? dungeon.dungeonDescription : "？？？");
    }

    /// <summary>
    /// 確定ボタン押下時の処理。
    /// 選択データを保存し、UniTaskCompletionSource を完了させる。
    /// 品出しゼロのまま確定しようとした場合は確認ポップアップを挟む
    /// （手ぶらで配信に突入すると売るものがなくやることがないため）。
    /// </summary>
    private void HandleConfirm()
    {
        if (_model.Selected.Count == 0 && _popUpManager != null)
        {
            bool hasAnyStock = _itemModel.RuntimeItems.Any(item => item != null && item.Stock.Value > 0);
            _popUpManager.Show(new PopUpData
            {
                Title = "品出しゼロで配信します",
                Message = hasAnyStock
                    ? "商品をひとつも並べていません。\nこのまま配信を始めると何も売れませんが、始めますか？"
                    : "在庫がひとつもありません……。\nこのまま配信を始めると何も売れませんが、始めますか？",
                ConfirmButtonText = "配信する",
                CancelButtonText = "やめる",
                Size = PopupSizeEnum.Medium,
                OnConfirm = ConfirmSelection,
            });
            return;
        }

        ConfirmSelection();
    }

    private void ConfirmSelection()
    {
        // 「前回と同じで確定」でも在庫を超えて持ち込まない
        _model.CleanupUnavailableItems(_itemModel);
        _model.SaveData();
        _itemModel.SaveData();
        _confirmTcs?.TrySetResult();
    }

    private void HandleSelected(string id)
    {
        // 在庫が0のアイテムは選択不可
        var runtime = _itemModel.GetRuntimeItem(id);
        if (runtime == null || runtime.Stock.Value <= 0) return;

        if (!_model.TryAdd(id)) return;

        // 左パネルを全件再描画のみ（AddSelectedItemとの二重追加を防止）
        _view.PopulateSelected(_model.Selected, _itemModel);

        _model.SaveData();
    }

    private void HandleDeselected(string id)
    {
        _model.Remove(id);
        _view.PopulateSelected(_model.Selected, _itemModel);
        _model.SaveData();
    }

    private void HandleAutoSelect()
    {
        var selected = BuildAutoSelection();
        _model.ReplaceSelection(selected);
        _view.PopulateSelected(_model.Selected, _itemModel);
        _model.SaveData();
        _view.SetQuickConfirmLabel(_model.Selected.Count);
    }

    /// <summary>
    /// 品ごとの有利・不利。判定は配信中の値動きと同じ（敵の属性ごとに ElementAttributeMapper.IsEffective / IsWeak）。
    /// 行き先の情報を買っていなければ全部「？」。
    /// </summary>
    private Func<RuntimeItemData, AttributeMatchup> BuildMatchupResolver()
    {
        if (!TryGetPurchasedDungeonInfo(out var dungeon) || dungeon == null)
            return _ => AttributeMatchup.Unknown;

        var enemyElements = GetDungeonEnemyElements(dungeon, _battleInputData.DungeonLevel);
        return item =>
        {
            int effective = 0, weak = 0;
            foreach (var element in enemyElements)
            {
                if (element == ElementType.None) continue;
                if (ElementAttributeMapper.IsEffective(item.ItemAttribute, element)) effective++;
                else if (ElementAttributeMapper.IsWeak(item.ItemAttribute, element)) weak++;
            }
            if (effective > weak) return AttributeMatchup.Advantage;
            if (weak > effective) return AttributeMatchup.Disadvantage;
            return AttributeMatchup.Neutral;
        };
    }

    private List<KeyValuePair<string, int>> BuildAutoSelection()
    {
        var dungeonInfoAvailable = TryGetPurchasedDungeonInfo(out var dungeon);
        var enemyElements = dungeonInfoAvailable
            ? GetDungeonEnemyElements(dungeon, _battleInputData.DungeonLevel)
            : new List<ElementType>();

        return _itemModel.RuntimeItems
            .Where(item => item != null && item.Stock.Value > 0)
            .Select(item => new
            {
                Item = item,
                Score = CalculateAutoSelectScore(item, dungeonInfoAvailable, dungeon, enemyElements)
            })
            .OrderByDescending(x => x.Score)
            .ThenByDescending(x => x.Item.Stock.Value)
            .Take(8)
            .Select(x => new KeyValuePair<string, int>(x.Item.ItemId, x.Item.Stock.Value))
            .ToList();
    }

    private float CalculateAutoSelectScore(
        RuntimeItemData item,
        bool dungeonInfoAvailable,
        DungeonInfoScriptableObj dungeon,
        List<ElementType> enemyElements)
    {
        float score = 0f;

        score += item.Demand.Value * 100f;
        score += item.SalesRate * 30f;
        score += Mathf.Log10(Mathf.Max(1, item.CurrentPrice.Value)) * 12f;
        score += Mathf.Min(item.Stock.Value, 20) * 1.5f;

        if (!dungeonInfoAvailable || dungeon == null)
        {
            return score;
        }

        if (item.ItemAttribute == dungeon.requiredAttribute)
        {
            score += 20f;
        }

        foreach (var element in enemyElements)
        {
            if (element == ElementType.None) continue;

            if (ElementAttributeMapper.IsEffective(item.ItemAttribute, element))
            {
                score += 35f;
            }
            else if (ElementAttributeMapper.IsWeak(item.ItemAttribute, element))
            {
                score -= 25f;
            }
        }

        return score;
    }

    private bool TryGetPurchasedDungeonInfo(out DungeonInfoScriptableObj dungeon)
    {
        dungeon = null;
        if (_battleInputData == null || _dungeonCatalog == null)
        {
            return false;
        }

        dungeon = _dungeonCatalog.GetDungeon(_battleInputData.DungeonKey);
        if (dungeon == null)
        {
            return false;
        }

        if (!SaveSystem.TryLoad(out var save) || save?.dungeons == null)
        {
            return false;
        }

        foreach (var savedDungeon in save.dungeons)
        {
            if (savedDungeon == null) continue;

            bool sameDungeon =
                savedDungeon.dungeonKey == _battleInputData.DungeonKey.ToString()
                || savedDungeon.dungeonKey == dungeon.dungeonName;

            if (sameDungeon)
            {
                return savedDungeon.isShowedInfo;
            }
        }

        return false;
    }

    private static List<ElementType> GetDungeonEnemyElements(DungeonInfoScriptableObj dungeon, int dungeonLevel)
    {
        var levelData = dungeon?.GetLevelData(dungeonLevel);
        if (levelData?.monsters == null)
        {
            return new List<ElementType>();
        }

        return levelData.monsters
            .Where(enemy => enemy != null)
            .Select(enemy => enemy.elementType)
            .Where(element => element != ElementType.None)
            .ToList();
    }

    public void Show() => _view.Show();
    public void Hide() { _model.SaveData(); _view.Hide(); }
    public void Dispose() => _d.Dispose();
}
