using System.Xml.Linq;
using Barotrauma.Plugins;

namespace VCE_NightVision;

internal sealed class NightVisionSamplePointSetting : StringSetting
{
    private const string Cursor = "Cursor";
    private const string Character = "Character";

    internal NightVisionSamplePointSetting() : base("vce.nightvision.samplepoint".ToIdentifier(), Cursor,
        TextManager.Get("vce.nightvision.samplepoint"))
    {
        ShowInUI = true;
        SyncMode = SettingSyncMode.NoSync;
    }

    internal bool SampleAtCharacter => Normalize(Value) == Character;

    internal void DetachUI()
    {
        if (MainUI == null) { return; }
        if (MainUI.GetAnyChild<GUIDropDown>() is { } dropdown)
        {
            if (GUI.KeyboardDispatcher?.Subscriber == dropdown) { GUI.KeyboardDispatcher.Subscriber = null; }
            dropdown.OnSelected = null;
            dropdown.OnAddedToGUIUpdateList = null;
            dropdown.RectTransform.Parent = null;
        }
        MainUI.RectTransform.Parent = null;
    }

    public override void Load(XElement element)
    {
        base.Load(element);
        Value = Normalize(Value);
    }

    public override void CreateUI()
    {
        MainUI = new GUIFrame(new RectTransform((1f, 0.12f), null), style: null);
        var vertical = new GUILayoutGroup(new RectTransform(Vector2.One, MainUI.RectTransform), isHorizontal: false);
        new GUITextBlock(new RectTransform((1f, 0.35f), vertical.RectTransform), Label);
        var dropdown = new GUIDropDown(new RectTransform((1f, 0.65f), vertical.RectTransform), elementCount: 2)
        {
            ToolTip = TextManager.Get("vce.nightvision.samplepoint.tooltip")
        };
        dropdown.AddItem(TextManager.Get("vce.nightvision.samplepoint.cursor"), Cursor);
        dropdown.AddItem(TextManager.Get("vce.nightvision.samplepoint.character"), Character);
        dropdown.SelectItem(Normalize(PendingValue));
        dropdown.OnSelected = (_, value) =>
        {
            PendingValue = Normalize(value as string);
            return true;
        };
        dropdown.OnAddedToGUIUpdateList = _ =>
        {
            dropdown.Enabled = CanClientEdit;
            var pending = Normalize(PendingValue);
            if (!Equals(dropdown.SelectedData, pending)) dropdown.SelectItem(pending);
        };
    }

    private static string Normalize(string? value) =>
        string.Equals(value, Character, StringComparison.OrdinalIgnoreCase) ? Character : Cursor;
}
