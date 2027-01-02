namespace EliTool.Core.Imaging;

/// <summary>
/// 图片标注文档：保存当前可见区域（原图坐标里的 <see cref="SourceRect"/>）、裁剪后的像素尺寸与标注项，
/// 并提供 50 步撤销/重做。裁剪、清空、删除与添加一样进入同一套历史栈。
/// 标注项不可变，历史快照只复制列表引用；所有变更通过 <see cref="Changed"/> 通知。
/// </summary>
public sealed class AnnotationDocument
{
    /// <summary>撤销与重做各自最多保留的步数。</summary>
    public const int MaxHistorySteps = 50;

    private sealed class Snapshot
    {
        public int Width;
        public int Height;
        public AnnotationRect SourceRect;
        public List<AnnotationItem> Items = new();

        public Snapshot Clone() => new()
        {
            Width = Width,
            Height = Height,
            SourceRect = SourceRect,
            Items = new List<AnnotationItem>(Items)
        };
    }

    private readonly List<Snapshot> _undo = new();
    private readonly List<Snapshot> _redo = new();
    private Snapshot _current;

    /// <summary>创建空文档（尚未导入图片）。</summary>
    public AnnotationDocument()
        : this(0, 0)
    {
    }

    /// <summary>以给定像素尺寸创建空白文档；宽高必须同时为 0（空文档）或同时大于 0。</summary>
    public AnnotationDocument(int width, int height)
    {
        ValidateImageSize(width, height, allowEmpty: true);
        _current = CreateInitialState(width, height);
    }

    /// <summary>当前文档（裁剪后）的像素宽度；未导入图片时为 0。</summary>
    public int Width => _current.Width;

    /// <summary>当前文档（裁剪后）的像素高度；未导入图片时为 0。</summary>
    public int Height => _current.Height;

    public bool HasImage => Width > 0 && Height > 0;

    /// <summary>当前可见区域在原图像素坐标中的矩形（初始为整张原图，裁剪后随之缩小）。</summary>
    public AnnotationRect SourceRect => _current.SourceRect;

    /// <summary>当前标注项（按绘制顺序，后添加的在最上层）。元素不可变。</summary>
    public IReadOnlyList<AnnotationItem> Items => _current.Items;

    public int Count => _current.Items.Count;

    public bool CanUndo => _undo.Count > 0;

    public bool CanRedo => _redo.Count > 0;

    public int UndoCount => _undo.Count;

    public int RedoCount => _redo.Count;

    /// <summary>下一个序号标注将获得的数字：已有序号的最大值 + 1；没有序号时为 1。</summary>
    public int NextNumber
    {
        get
        {
            int max = 0;
            foreach (AnnotationItem item in _current.Items)
            {
                if (item.Kind == AnnotationKind.Number && item.Number > max)
                {
                    max = item.Number;
                }
            }

            return max + 1;
        }
    }

    /// <summary>文档内容（标注、尺寸、裁剪区域、撤销状态）发生变化时触发。</summary>
    public event EventHandler Changed;

    /// <summary>重置为一张新图片：清空标注与全部历史。</summary>
    public void SetImage(int width, int height)
    {
        ValidateImageSize(width, height, allowEmpty: false);
        _current = CreateInitialState(width, height);
        _undo.Clear();
        _redo.Clear();
        OnChanged();
    }

    /// <summary>丢弃当前图片、标注与历史，回到空文档。</summary>
    public void ClearImage()
    {
        _current = CreateInitialState(0, 0);
        _undo.Clear();
        _redo.Clear();
        OnChanged();
    }

    /// <summary>
    /// 添加一个标注并返回文档中保存的副本。序号标注的 Number 会被自动改写为 <see cref="NextNumber"/>；
    /// 其余字段保持不变。校验失败抛 <see cref="ArgumentException"/>，无图片时抛 <see cref="InvalidOperationException"/>。
    /// </summary>
    public AnnotationItem Add(AnnotationItem item)
    {
        if (item is null)
        {
            throw new ArgumentNullException(nameof(item));
        }

        if (!HasImage)
        {
            throw new InvalidOperationException("尚未导入图片，无法添加标注。");
        }

        ValidateItem(item);
        AnnotationItem copy = item.Clone();
        if (copy.Kind == AnnotationKind.Number)
        {
            copy = copy.WithNumber(NextNumber);
        }

        PushUndo();
        _current.Items.Add(copy);
        OnChanged();
        return copy;
    }

    /// <summary>按 Id 删除一条标注；不存在时返回 false，不产生历史记录。</summary>
    public bool Remove(Guid id)
    {
        int index = _current.Items.FindIndex(item => item.Id == id);
        if (index < 0)
        {
            return false;
        }

        PushUndo();
        _current.Items.RemoveAt(index);
        OnChanged();
        return true;
    }

    /// <summary>一次删除多条标注（橡皮擦一次拖动只占一步撤销）；返回实际删除的条数。</summary>
    public int RemoveRange(IEnumerable<Guid> ids)
    {
        if (ids is null)
        {
            return 0;
        }

        var targets = new HashSet<Guid>(ids);
        if (targets.Count == 0)
        {
            return 0;
        }

        int matchCount = 0;
        foreach (AnnotationItem item in _current.Items)
        {
            if (targets.Contains(item.Id))
            {
                matchCount++;
            }
        }

        if (matchCount == 0)
        {
            return 0;
        }

        PushUndo();
        _current.Items.RemoveAll(item => targets.Contains(item.Id));
        OnChanged();
        return matchCount;
    }

    /// <summary>橡皮擦：命中测试最上层（最后添加）的一条标注并删除；返回被删除的标注，未命中返回 null。</summary>
    public AnnotationItem EraseAt(AnnotationPoint point, double tolerance = 0d)
    {
        for (int i = _current.Items.Count - 1; i >= 0; i--)
        {
            AnnotationItem item = _current.Items[i];
            if (ImageAnnotationGeometry.HitTest(item, point, tolerance))
            {
                PushUndo();
                _current.Items.RemoveAt(i);
                OnChanged();
                return item;
            }
        }

        return null;
    }

    /// <summary>清空全部标注（一步撤销，可恢复）；没有标注时返回 false。</summary>
    public bool Clear()
    {
        if (_current.Items.Count == 0)
        {
            return false;
        }

        PushUndo();
        _current.Items.Clear();
        OnChanged();
        return true;
    }

    /// <summary>
    /// 按整数像素矩形裁剪：更新文档尺寸与 <see cref="SourceRect"/>，把所有标注平移到新坐标系，
    /// 并丢弃平移后完全落在新画面之外的标注。请求会被规范化并夹取到当前文档范围；
    /// 空区域、整图区域或无效请求返回 false（不产生历史记录）。
    /// </summary>
    public bool Crop(AnnotationCropRect crop)
    {
        if (!HasImage)
        {
            return false;
        }

        AnnotationCropRect clamped = ImageAnnotationGeometry.ClampCrop(crop.ToRect(), Width, Height);
        if (clamped.IsEmpty)
        {
            return false;
        }

        if (clamped.X == 0 && clamped.Y == 0 && clamped.Width == Width && clamped.Height == Height)
        {
            return false;
        }

        PushUndo();
        var visibleArea = new AnnotationRect(0, 0, clamped.Width, clamped.Height);
        var nextItems = new List<AnnotationItem>(_current.Items.Count);
        foreach (AnnotationItem item in _current.Items)
        {
            AnnotationItem moved = item.Translate(-clamped.X, -clamped.Y);
            if (moved.Bounds.Intersects(visibleArea))
            {
                nextItems.Add(moved);
            }
        }

        AnnotationRect previousSource = _current.SourceRect;
        _current.SourceRect = new AnnotationRect(
            previousSource.X + clamped.X,
            previousSource.Y + clamped.Y,
            clamped.Width,
            clamped.Height);
        _current.Width = clamped.Width;
        _current.Height = clamped.Height;
        _current.Items = nextItems;
        OnChanged();
        return true;
    }

    /// <summary>撤销最近一步；没有可撤销内容时返回 false。</summary>
    public bool Undo()
    {
        if (_undo.Count == 0)
        {
            return false;
        }

        _redo.Add(_current.Clone());
        _current = _undo[_undo.Count - 1];
        _undo.RemoveAt(_undo.Count - 1);
        OnChanged();
        return true;
    }

    /// <summary>重做最近一次被撤销的步骤；没有可重做内容时返回 false。</summary>
    public bool Redo()
    {
        if (_redo.Count == 0)
        {
            return false;
        }

        _undo.Add(_current.Clone());
        _current = _redo[_redo.Count - 1];
        _redo.RemoveAt(_redo.Count - 1);
        OnChanged();
        return true;
    }

    private static Snapshot CreateInitialState(int width, int height) => new()
    {
        Width = width,
        Height = height,
        SourceRect = new AnnotationRect(0, 0, width, height),
        Items = new List<AnnotationItem>()
    };

    private void PushUndo()
    {
        _undo.Add(_current.Clone());
        if (_undo.Count > MaxHistorySteps)
        {
            _undo.RemoveAt(0);
        }

        _redo.Clear();
    }

    private void OnChanged() => Changed?.Invoke(this, EventArgs.Empty);

    private static void ValidateImageSize(int width, int height, bool allowEmpty)
    {
        if (width < 0 || height < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "图片宽高不能为负数。");
        }

        bool empty = width == 0 && height == 0;
        if ((width == 0) != (height == 0))
        {
            throw new ArgumentException("图片宽度与高度必须同时为 0 或同时大于 0。");
        }

        if (empty && !allowEmpty)
        {
            throw new ArgumentException("图片宽高必须大于 0。");
        }
    }

    private static void ValidateItem(AnnotationItem item)
    {
        if (item.Kind == AnnotationKind.Eraser || item.Kind == AnnotationKind.Crop)
        {
            throw new ArgumentException("橡皮擦与裁剪是文档级操作，不能作为标注项添加。", nameof(item));
        }

        if (item.Points is null || item.Points.Count == 0)
        {
            throw new ArgumentException("标注至少需要一个点。", nameof(item));
        }

        foreach (AnnotationPoint point in item.Points)
        {
            if (!point.IsFinite)
            {
                throw new ArgumentException("标注坐标必须是有限数值。", nameof(item));
            }
        }

        if (!double.IsFinite(item.StrokeWidth) || item.StrokeWidth <= 0d)
        {
            throw new ArgumentException("线宽必须是大于 0 的有限数值。", nameof(item));
        }

        switch (item.Kind)
        {
            case AnnotationKind.Rectangle:
            case AnnotationKind.Ellipse:
            case AnnotationKind.Mosaic:
            case AnnotationKind.Blur:
            {
                if (item.Points.Count < 2)
                {
                    throw new ArgumentException("矩形类标注需要起点与终点两个点。", nameof(item));
                }

                AnnotationRect rect = AnnotationRect.FromPoints(item.Points[0], item.Points[item.Points.Count - 1]);
                if (rect.Width <= 0d || rect.Height <= 0d)
                {
                    throw new ArgumentException("矩形类标注的宽高必须大于 0。", nameof(item));
                }

                break;
            }
            case AnnotationKind.Line:
            case AnnotationKind.Arrow:
                if (item.Points.Count < 2 || ImageAnnotationGeometry.Distance(item.Points[0], item.Points[item.Points.Count - 1]) < 0.5d)
                {
                    throw new ArgumentException("直线/箭头需要两个不重合的端点。", nameof(item));
                }

                break;
            case AnnotationKind.Pen:
            case AnnotationKind.Highlight:
                if (item.Points.Count < 2)
                {
                    throw new ArgumentException("画笔/高亮至少需要两个点。", nameof(item));
                }

                break;
            case AnnotationKind.Text:
                if (string.IsNullOrWhiteSpace(item.Text))
                {
                    throw new ArgumentException("文字标注的内容不能为空。", nameof(item));
                }

                if (!double.IsFinite(item.FontSize) || item.FontSize <= 0d)
                {
                    throw new ArgumentException("文字标注的字号必须大于 0。", nameof(item));
                }

                break;
            case AnnotationKind.Number:
                if (!double.IsFinite(item.FontSize) || item.FontSize <= 0d)
                {
                    throw new ArgumentException("序号标注的字号必须大于 0。", nameof(item));
                }

                break;
            default:
                throw new ArgumentException($"不支持的标注类型：{item.Kind}。", nameof(item));
        }
    }
}
