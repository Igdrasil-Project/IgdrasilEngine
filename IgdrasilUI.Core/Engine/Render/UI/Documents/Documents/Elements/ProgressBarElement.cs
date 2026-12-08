using System;
using IgdrasilEngine.Engine.Render.UI.Documents;

namespace IgdrasilEngine.Engine.Render.UI.Documents.Elements;

public class ProgressBarElement : Element
{
    private float _progress = 0f;

    public ProgressBarElement()
    {
        TagName = "progressbar";
    }

    public float Progress
    {
        get => _progress;
        set
        {
            if (Math.Abs(_progress - value) < float.Epsilon) return;
            var old = _progress;
            _progress = Math.Clamp(value, 0f, 1f);
            InvokeValueChange("progress", _progress, old);
        }
    }
}
