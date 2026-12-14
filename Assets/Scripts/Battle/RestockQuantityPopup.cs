using System.Threading;
using Cysharp.Threading.Tasks;
using R3;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// バトル中の在庫補充ポップアップ。
/// 鍛冶屋の購入UI（ItemDetailPanel）をそのまま流用し、数量スライダー・±ボタン・
/// 合計金額表示・購入ボタンで補充数を決める。
/// ShowAsync は選択された数量を返す（キャンセル時は 0）。
/// </summary>
public class RestockQuantityPopup : MonoBehaviour
{
    [Tooltip("ディム背景を含むポップアップ全体のルート")]
    [SerializeField] private GameObject panel;
    [Tooltip("鍛冶屋と同じ購入パネル（FightScene 内に複製したもの）")]
    [SerializeField] private ItemDetailPanel detailPanel;
    [SerializeField] private Button cancelButton;
    [SerializeField] private TextMeshProUGUI titleText;

    private int _quantity;
    private int _maxQuantity;
    private UniTaskCompletionSource<int> _tcs;
    private CompositeDisposable _showDisposables;

    private void Awake()
    {
        if (cancelButton) cancelButton.onClick.AddListener(() => Close(0));
        if (panel) panel.SetActive(false);

        // パッド/キー: 表示中は最前面のモーダル。B でキャンセル、最初は数量スライダー
        if (panel)
        {
            var scope = UIFocusScope.GetOrAdd(panel);
            scope.Modal = true;
            scope.Priority = 50;
            scope.RememberLastSelected = false;
            if (cancelButton) scope.SetCancelButton(cancelButton);
            var slider = detailPanel != null ? detailPanel.GetComponentInChildren<Slider>(true) : null;
            if (slider != null) scope.FirstSelected = slider;
        }
    }

    /// <summary>
    /// 補充ポップアップを表示する。
    /// </summary>
    /// <param name="runtime">補充するアイテム</param>
    /// <param name="unitCost">1個あたりの費用（基準価格）</param>
    /// <param name="maxQuantity">購入可能な最大数（0以下なら購入不可）</param>
    /// <param name="recommendScore">おすすめ度（鍛冶屋と同じ計算値）</param>
    /// <returns>選択された数量（キャンセル時は 0）</returns>
    public async UniTask<int> ShowAsync(RuntimeItemData runtime, int unitCost, int maxQuantity, float recommendScore, CancellationToken token)
    {
        if (detailPanel == null)
        {
            Debug.LogError("[RestockQuantityPopup] detailPanel が未配線です。");
            return 0;
        }

        // ルート自体が非アクティブだと panel を出しても表示されない（シーン初期状態が
        // OFF でも動くように自分ごと起こす。このとき Awake が走り panel は一旦 OFF になるが、
        // 直後の SetActive(true) で正しく表示される）
        if (!gameObject.activeSelf) gameObject.SetActive(true);

        _maxQuantity = Mathf.Max(0, maxQuantity);
        _quantity = Mathf.Clamp(10, _maxQuantity > 0 ? 1 : 0, _maxQuantity); // 既定10個（買える範囲に丸める）

        // 勇者の HP/MP（StatusCanvas）は配信 UI より前に描かれ、補充パネルに数字が被るので出している間は隠す
        CharacterView.SetAllOverlayStatusSuppressed(true);

        if (titleText) titleText.text = $"「{runtime.ItemName}」を補充";
        // #1 ぽよんと開く（閉じ演出の途中なら取り消して開く。表示状態は呼んだ時点で決まる）
        if (panel) UIMotion.Open(panel);

        // 鍛冶屋と同じ表示（アイコン・チャート・市場分析）。チャートは配信中の価格変動を表示
        detailPanel.ShowItem(runtime, unitCost, recommendScore, useBattleHistory: true);
        // 費用は補充単価（その時の配信の値段 × 補充の率）で計算する
        detailPanel.SetPrice(unitCost);
        detailPanel.SetMaxQuantity(_maxQuantity);
        detailPanel.SetQuantity(_quantity);

        // パネル操作の購読（表示中のみ）
        _showDisposables = new CompositeDisposable();
        detailPanel.OnDisplayQuantityChanged
            .Subscribe(q => _quantity = Mathf.Clamp(q, 0, _maxQuantity))
            .AddTo(_showDisposables);
        detailPanel.OnStepClicked
            .Subscribe(step =>
            {
                _quantity = Mathf.Clamp(_quantity + step, 0, _maxQuantity);
                detailPanel.SetQuantity(_quantity);
            })
            .AddTo(_showDisposables);
        detailPanel.OnPurchaseClicked
            .Subscribe(_ => Close(_quantity))
            .AddTo(_showDisposables);

        _tcs = new UniTaskCompletionSource<int>();
        int result;
        try
        {
            // キャンセル（バトル終了等）時は 0 扱いで閉じる
            using (token.Register(() => _tcs.TrySetResult(0)))
            {
                result = await _tcs.Task;
            }
        }
        finally
        {
            _showDisposables?.Dispose();
            _showDisposables = null;
            _tcs = null;
            // #1 縮んで閉じる（0.15 秒。省略モード・非表示中は即）。中身は閉じ終わってから隠す
            // （閉じる途中に次の ShowAsync が来たら Open が取り消すので、そのときは隠さない）
            // HP/MP は閉じ終わってから戻す（閉じる演出の間に数字が前に出ないように）
            if (panel) UIMotion.Close(panel, () =>
            {
                if (_tcs != null) return;
                if (detailPanel != null) detailPanel.Hide();
                CharacterView.SetAllOverlayStatusSuppressed(false);
            });
            else
            {
                detailPanel.Hide();
                CharacterView.SetAllOverlayStatusSuppressed(false);
            }
        }
        return result;
    }

    private void Close(int result) => _tcs?.TrySetResult(result);

    private void OnDestroy() => _showDisposables?.Dispose();
}
