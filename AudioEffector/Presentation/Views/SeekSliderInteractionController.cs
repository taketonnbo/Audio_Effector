using System;
using System.Windows.Controls;

namespace AudioEffector.Presentation.Views;

/// <summary>
/// シークバー <see cref="Slider"/> のドラッグ操作とトラック直接クリック操作を排他制御する内部コントローラ。
/// </summary>
internal sealed class SeekSliderInteractionController
{
    private bool _isDragging;
    private bool _isPointerPressed;
    private Slider? _pressedSlider;

    /// <summary>
    /// 現在シークバーのつまみをドラッグ中かどうかを取得します。
    /// </summary>
    public bool IsDragging => _isDragging;

    /// <summary>
    /// 現在シークバー上で左ボタン押下中かどうかを取得します。
    /// </summary>
    public bool IsPointerPressed => _isPointerPressed;

    /// <summary>
    /// シークバー上でマウス左ボタンが押下された際の処理を行います。
    /// </summary>
    /// <param name="slider">押下された対象のシークバー。</param>
    public void OnPreviewMouseLeftButtonDown(Slider? slider)
    {
        if (slider == null)
        {
            return;
        }

        _isPointerPressed = true;
        _pressedSlider = slider;
    }

    /// <summary>
    /// シークバー上でマウス左ボタンが離された際の処理を行います。
    /// つまみドラッグを経由しないトラック直接クリックの場合のみ <paramref name="seekAction"/> を呼び出します。
    /// </summary>
    /// <param name="slider">左ボタンが離された対象のシークバー。</param>
    /// <param name="seekAction">確定したシーク値（0.0〜100.0）を適用するコールバック。</param>
    public void OnPreviewMouseLeftButtonUp(Slider? slider, Action<double> seekAction)
    {
        bool wasPressedOnSameSlider = _isPointerPressed && ReferenceEquals(_pressedSlider, slider);
        _isPointerPressed = false;
        _pressedSlider = null;

        if (!wasPressedOnSameSlider || _isDragging || slider == null)
        {
            return;
        }

        seekAction(slider.Value);
    }

    /// <summary>
    /// つまみのドラッグ開始時の処理を行います。
    /// </summary>
    /// <param name="beginDragAction">ドラッグ開始時の再生一時停止等を実行するコールバック。</param>
    public void OnDragStarted(Action beginDragAction)
    {
        _isPointerPressed = false;
        _pressedSlider = null;

        if (_isDragging)
        {
            return;
        }

        _isDragging = true;
        beginDragAction();
    }

    /// <summary>
    /// つまみのドラッグ完了時の処理を行います。
    /// </summary>
    /// <param name="endDragAction">ドラッグ完了時の再生再開等を実行するコールバック。</param>
    public void OnDragCompleted(Action endDragAction)
    {
        _isPointerPressed = false;
        _pressedSlider = null;

        if (!_isDragging)
        {
            return;
        }

        _isDragging = false;
        endDragAction();
    }

    /// <summary>
    /// マウスキャプチャ喪失時の状態リセットを行います。
    /// </summary>
    /// <param name="slider">キャプチャを喪失したシークバー。</param>
    public void OnLostMouseCapture(Slider? slider)
    {
        if (!_isDragging && ReferenceEquals(_pressedSlider, slider))
        {
            _isPointerPressed = false;
            _pressedSlider = null;
        }
    }

    /// <summary>
    /// マウスカーソル離脱時の状態リセットを行います。
    /// </summary>
    /// <param name="slider">マウスが離脱したシークバー。</param>
    /// <param name="isLeftButtonReleased">左ボタンが既に離されている場合は <c>true</c>。</param>
    public void OnMouseLeave(Slider? slider, bool isLeftButtonReleased)
    {
        if (isLeftButtonReleased && !_isDragging && ReferenceEquals(_pressedSlider, slider))
        {
            _isPointerPressed = false;
            _pressedSlider = null;
        }
    }

    /// <summary>
    /// ウィンドウ終了時に押下状態およびドラッグ状態を安全に解除します。
    /// </summary>
    /// <param name="endDragAction">ドラッグ中だった場合に解除処理を実行するコールバック。</param>
    public void ResetOnClose(Action endDragAction)
    {
        _isPointerPressed = false;
        _pressedSlider = null;

        if (_isDragging)
        {
            _isDragging = false;
            endDragAction();
        }
    }
}
