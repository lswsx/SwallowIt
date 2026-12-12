namespace SwallowIt;

internal sealed class NoticeLevelMenu : ToolStripMenuItem
{
    private readonly Func<NoticeLevel> _getLevel;
    private readonly Action<NoticeLevel> _setLevel;
    private readonly ToolStripMenuItem _allItem;
    private readonly ToolStripMenuItem _importantItem;
    private readonly ToolStripMenuItem _noneItem;

    public NoticeLevelMenu(Func<NoticeLevel> getLevel, Action<NoticeLevel> setLevel)
        : base("提示方式(&T)")
    {
        _getLevel = getLevel;
        _setLevel = setLevel;

        _allItem = CreateItem("全部提示", NoticeLevel.All);
        _importantItem = CreateItem("仅重要提示", NoticeLevel.Important);
        _noneItem = CreateItem("关闭提示", NoticeLevel.None);

        DropDownItems.AddRange([_allItem, _importantItem, _noneItem]);
        DropDownOpening += (_, _) => Refresh();
        Refresh();
    }

    public void Refresh()
    {
        var level = _getLevel();
        _allItem.Checked = level == NoticeLevel.All;
        _importantItem.Checked = level == NoticeLevel.Important;
        _noneItem.Checked = level == NoticeLevel.None;
    }

    private ToolStripMenuItem CreateItem(string text, NoticeLevel level)
    {
        var item = new ToolStripMenuItem(text);
        item.Click += (_, _) =>
        {
            _setLevel(level);
            Refresh();
        };

        return item;
    }
}
