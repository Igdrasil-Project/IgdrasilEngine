namespace IgdrasilEngine.Engine.Render.UI.Documents.Elements;

public enum TextAlignment
{
    Left,
    Center,
    Right,
    Justify
}

public class TextElement : Element
{
    private string _text = string.Empty;

    public TextElement()
    {
        TagName = "text";
    }

    public TextElement(string text) : this()
    {
        _text = text;
    }

    public string Text
    {
        get => _text;
        set
        {
            if (_text == value) return;
            var old = _text;
            _text = value;
            InvokeValueChange("text", value, old);
        }
    }

    private TextAlignment _alignment = TextAlignment.Left;
    public TextAlignment Alignment
    {
        get => _alignment;
        set
        {
            if (_alignment == value) return;
            var old = _alignment;
            _alignment = value;
            InvokeValueChange("text-align", value, old);
        }
    }
}
