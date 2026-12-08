using Barotrauma.Items.Components;
using Microsoft.Xna.Framework.Graphics;

namespace VCE_FCS;

public partial class FireControlSystem
{
    // Shared palette matching Barotrauma submarine consoles (AmmoLoader / NavTerminal aesthetic).
    private static readonly Color PanelBg = new(20, 29, 30, 244);
    private static readonly Color InnerBg = new(11, 18, 20, 250);
    private static readonly Color DigitalBg = new(9, 16, 18, 252);
    private static readonly Color PanelOutline = new(72, 95, 91, 255);
    private static readonly Color TextMuted = new(170, 192, 188, 255);
    private static readonly Color AccentCyan = new(112, 220, 232, 255);
    private static readonly Color AccentAmber = new(243, 172, 62, 255);
    private static readonly Color AccentGreen = new(126, 224, 152, 255);
    private static readonly Color AccentRed = new(240, 102, 102, 255);
    private static readonly Color HardpointHeaderBg = new(34, 49, 51, 255);
    private static readonly Color MunitionRowBg = new(25, 37, 39, 255);
    private static readonly Color MunitionReadyBg = new(28, 50, 44, 255);
    private static readonly Color TargetSelectedBg = new(36, 60, 64, 255);

    private const float RefreshInterval = 0.2f;
    private const float ToastDuration = 3.5f;
    private const float SonarHitRadiusPx = 22f;

    // Main console widgets.
    private GUIListBox? weaponsList;
    private GUIListBox? targetsList;
    private GUITextBlock? weaponsHeaderHint;
    private GUITextBlock? targetsHeaderLabel;
    private GUITextBlock? powerStatusLabel;
    private GUITextBlock? sonarStatusLabel;
    private GUITextBlock? trackingModeLabel;
    private GUITextBlock? trackingModeSubLabel;
    private GUITextBlock? sonarScaleLabel;
    private GUITextBlock? sonarRangeLabel;
    private GUIFrame? selectedTargetBox;
    private GUITextBlock? selectedTargetHeader;
    private GUITextBlock? selectedTargetDetails;
    private GUIButton? openTargetMenuButton;
    private GUIButton? crossOutpostMenuButton;
    private GUICustomComponent? scaleKnobView;
    private GUITextBlock? statusToastLabel;

    // Rotary knob drag state.
    private bool draggingScaleKnob;
    private float knobDragStartY;
    private float knobDragStartZoom;

    // Cached snapshots for UI rendering and hit-testing.
    private IReadOnlyList<FcsHardpointEntry> cachedHardpoints = [];
    private IReadOnlyList<FcsTarget> cachedTargets = [];
    private IReadOnlyList<FcsActiveMunition> cachedActiveMunitions = [];
    private readonly Dictionary<string, (GUITextBlock SubLine, GUITextBlock? DlTag)> targetRowBindings = new(StringComparer.Ordinal);
    private string lastWeaponsSignature = "";
    private string lastTargetsSignature = "";
    private string? hoveredTargetId;
    private string? hoveredMunitionId;
    private float listRefreshTimer;
    private bool listsDirty = true;

    // Transient feedback toast (launch, retarget, warnings).
    private string toastText = "";
    private Color toastColor = AccentCyan;
    private float toastTimer;

    // Cached circle texture for knob & tactical reticles.
    private static Texture2D? knobCircleTexture;

    partial void InitFcsClient()
    {
        listsDirty = true;
    }

    private LocalizedString L(string key)
    {
        var original = TextManager.Get("vce.fcs." + key);
        return string.IsNullOrEmpty(TextPrefix) ? original : TextManager.Get(TextPrefix + key).Fallback(original);
    }

    private void ShowToast(string text, Color color)
    {
        toastText = text;
        toastColor = color;
        toastTimer = ToastDuration;
        if (statusToastLabel != null)
        {
            statusToastLabel.Text = text;
            statusToastLabel.TextColor = color;
            statusToastLabel.Visible = !string.IsNullOrEmpty(text);
        }
    }

    public override void CreateGUI()
    {
        if (GuiFrame == null) { return; }
        GuiFrame.ClearChildren();

        // Reset sub-panel references on resolution change / rebuild.
        targetMenuFrame = null;
        crossOutpostFrame = null;
        weaponsList = null;
        targetsList = null;
        targetRowBindings.Clear();
        lastWeaponsSignature = "";
        lastTargetsSignature = "";
        draggingScaleKnob = false;

        AllowUIOverlap = true;
        TryCreateDragHandle();

        // Hidden base-Sonar widgets so Sonar.UpdateGUIElements / OnItemLoaded / ClientEventRead never NRE.
        var hiddenHost = new GUIFrame(new RectTransform(new Point(40, 20), GuiFrame.RectTransform, Anchor.TopLeft), style: null)
        {
            Visible = false,
            CanBeFocused = false,
            IgnoreLayoutGroups = true
        };
        passiveTickBox = new GUITickBox(new RectTransform(Vector2.One, hiddenHost.RectTransform), "", style: "")
        {
            Visible = false,
            CanBeFocused = false
        };
        activeTickBox = new GUITickBox(new RectTransform(Vector2.One, hiddenHost.RectTransform), "", style: "")
        {
            Visible = false,
            CanBeFocused = false
        };
        zoomSlider = new GUIScrollBar(new RectTransform(Vector2.One, hiddenHost.RectTransform), barSize: 0.15f, isHorizontal: true, style: "DeviceSlider")
        {
            Visible = false,
            CanBeFocused = false,
            BarScroll = MathUtils.InverseLerp(MinZoom, MaxZoom, zoom),
            OnMoved = (_, scroll) =>
            {
                SetSonarZoom(MathHelper.Lerp(MinZoom, MaxZoom, scroll));
                return true;
            }
        };
        mineralScannerSwitch = null;

        int gap = Math.Max(6, (int)(10 * GUI.SlicedSpriteScale));
        int sideInset = Math.Max(8, GUIStyle.ItemFrameMargin.X / 2);
        int topInset = GUIStyle.ItemFrameTopBarHeight + gap;

        var root = new GUILayoutGroup(
            new RectTransform(GuiFrame.Rect.Size - new Point(sideInset * 2, topInset + sideInset), GuiFrame.RectTransform)
            {
                AbsoluteOffset = new Point(sideInset, topInset)
            },
            isHorizontal: true)
        {
            AbsoluteSpacing = gap,
            Stretch = false
        };

        int totalW = Math.Max(1, root.Rect.Width);
        int totalH = Math.Max(1, root.Rect.Height);
        int leftW = (int)(totalW * 0.24f);
        int rightW = (int)(totalW * 0.25f);
        int centerW = Math.Max(1, totalW - leftW - rightW - gap * 2);

        BuildLeftColumn(root, leftW, totalH, gap);
        BuildCenterColumn(root, centerW, totalH, gap);
        BuildRightColumn(root, rightW, totalH, gap);

        // Keep native TryCreateDragHandle() layout intact (top-left gear button + top-center drag bar).
        if (GuiFrame.GetChild<GUIDragHandle>() is { } handle)
        {
            handle.DragArea = new Rectangle(0, 0, GameMain.GraphicsWidth, GameMain.GraphicsHeight);
        }

        UpdateGUIElements();
        listsDirty = true;
    }

    private void BuildLeftColumn(GUILayoutGroup root, int width, int height, int gap)
    {
        var leftCol = new GUILayoutGroup(new RectTransform(new Point(width, height), root.RectTransform), isHorizontal: false)
        {
            AbsoluteSpacing = gap
        };

        int bottomH = Math.Max((int)(88 * GUI.Scale), (int)(height * 0.16f));
        int topH = Math.Max(1, height - bottomH - gap);

        // Top: Weapons Control (Hardpoints -> Munitions)
        var weaponsPanel = CreateFramedPanel(leftCol.RectTransform, new Point(width, topH));
        int pad = Math.Max(6, (int)(8 * GUI.Scale));
        var weaponsLayout = new GUILayoutGroup(
            new RectTransform(new Point(width - pad * 2, topH - pad * 2), weaponsPanel.RectTransform, Anchor.Center),
            isHorizontal: false)
        {
            AbsoluteSpacing = Math.Max(4, (int)(6 * GUI.Scale))
        };

        int headerH = Math.Max(22, (int)(28 * GUI.Scale));
        var headerRow = new GUILayoutGroup(new RectTransform(new Point(weaponsLayout.Rect.Width, headerH), weaponsLayout.RectTransform),
            isHorizontal: true, childAnchor: Anchor.CenterLeft);
        new GUITextBlock(new RectTransform(new Vector2(0.68f, 1f), headerRow.RectTransform),
            L("weaponscontrol"), GUIStyle.TextColorBright, GUIStyle.SubHeadingFont, Alignment.CenterLeft)
        {
            AutoScaleHorizontal = true,
            Padding = Vector4.Zero,
            CanBeFocused = false
        };
        weaponsHeaderHint = new GUITextBlock(new RectTransform(new Vector2(0.32f, 1f), headerRow.RectTransform),
            "", AccentAmber, GUIStyle.SmallFont, Alignment.CenterRight)
        {
            AutoScaleHorizontal = true,
            Padding = Vector4.Zero,
            CanBeFocused = false
        };

        new GUIFrame(new RectTransform(new Point(weaponsLayout.Rect.Width, 2), weaponsLayout.RectTransform), style: "HorizontalLine")
        {
            CanBeFocused = false
        };

        int listH = Math.Max(1, weaponsLayout.Rect.Height - headerH - 2 - weaponsLayout.AbsoluteSpacing * 2);
        weaponsList = new GUIListBox(new RectTransform(new Point(weaponsLayout.Rect.Width, listH), weaponsLayout.RectTransform))
        {
            AutoHideScrollBar = false,
            KeepSpaceForScrollBar = true,
            CurrentSelectMode = GUIListBox.SelectMode.None,
            Spacing = Math.Max(3, (int)(4 * GUI.Scale)),
            ToolTip = L("weaponscontrolhint")
        };

        // Bottom: Sonar / Power Status Switch + Status Display
        var powerPanel = CreateFramedPanel(leftCol.RectTransform, new Point(width, bottomH));
        var powerInner = new GUILayoutGroup(
            new RectTransform(new Point(width - pad * 2, bottomH - pad * 2), powerPanel.RectTransform, Anchor.Center),
            isHorizontal: true, childAnchor: Anchor.CenterLeft)
        {
            AbsoluteSpacing = pad
        };

        int switchW = Math.Max(28, (int)(powerInner.Rect.Width * 0.24f));
        SonarModeSwitch = new GUIButton(
            new RectTransform(new Point(switchW, powerInner.Rect.Height), powerInner.RectTransform),
            string.Empty, style: "SwitchVertical")
        {
            Selected = CurrentMode == Mode.Active,
            Enabled = true,
            ClickSound = GUISoundType.UISwitch,
            ToolTip = L("sonarpowerswitchtip"),
            OnClicked = (button, _) =>
            {
                button.Selected = !button.Selected;
                CurrentMode = button.Selected ? Mode.Active : Mode.Passive;
                if (GameMain.Client != null)
                {
                    unsentChanges = true;
                    correctionTimer = CorrectionDelay;
                }
                return true;
            }
        };

        int dispW = Math.Max(1, powerInner.Rect.Width - switchW - pad);
        var powerDispFrame = CreateDigitalDisplay(powerInner.RectTransform, new Point(dispW, powerInner.Rect.Height));
        var powerDispGroup = new GUILayoutGroup(
            new RectTransform(new Vector2(0.92f, 0.84f), powerDispFrame.RectTransform, Anchor.Center),
            isHorizontal: false)
        {
            Stretch = true
        };
        powerStatusLabel = new GUITextBlock(new RectTransform(new Vector2(1f, 0.5f), powerDispGroup.RectTransform),
            "", AccentGreen, GUIStyle.SmallFont, Alignment.Center)
        {
            AutoScaleHorizontal = true,
            Padding = Vector4.Zero,
            CanBeFocused = false
        };
        sonarStatusLabel = new GUITextBlock(new RectTransform(new Vector2(1f, 0.5f), powerDispGroup.RectTransform),
            "", AccentAmber, GUIStyle.SmallFont, Alignment.Center)
        {
            AutoScaleHorizontal = true,
            Padding = Vector4.Zero,
            CanBeFocused = false
        };
    }

    private void BuildCenterColumn(GUILayoutGroup root, int width, int height, int gap)
    {
        var centerCol = new GUILayoutGroup(new RectTransform(new Point(width, height), root.RectTransform), isHorizontal: false)
        {
            AbsoluteSpacing = gap
        };

        int topControlH = Math.Clamp((int)(height * 0.24f), (int)(122 * GUI.Scale), (int)(178 * GUI.Scale));
        int sonarAreaH = Math.Max(1, height - topControlH - gap);

        // Top Control Box: Left (SRC/TRK Switch + Scale Knob) | Right (Selected Target + Open Target Menu)
        var topPanel = CreateFramedPanel(centerCol.RectTransform, new Point(width, topControlH));
        int pad = Math.Max(6, (int)(8 * GUI.Scale));
        var topRow = new GUILayoutGroup(
            new RectTransform(new Point(width - pad * 2, topControlH - pad * 2), topPanel.RectTransform, Anchor.Center),
            isHorizontal: true, childAnchor: Anchor.CenterLeft)
        {
            AbsoluteSpacing = pad
        };

        int leftCtrlW = (int)(topRow.Rect.Width * 0.50f);
        int rightCtrlW = Math.Max(1, topRow.Rect.Width - leftCtrlW - pad);
        int rowGap = Math.Max(4, (int)(6 * GUI.Scale));
        int ctrlRowH = Math.Max(1, (topRow.Rect.Height - rowGap) / 2);

        var leftControls = new GUILayoutGroup(
            new RectTransform(new Point(leftCtrlW, topRow.Rect.Height), topRow.RectTransform),
            isHorizontal: false)
        {
            AbsoluteSpacing = rowGap
        };

        // Row 1: Tracking Mode Switch + SRC/TRK Disp
        var modeRow = new GUILayoutGroup(
            new RectTransform(new Point(leftCtrlW, ctrlRowH), leftControls.RectTransform),
            isHorizontal: true, childAnchor: Anchor.CenterLeft)
        {
            AbsoluteSpacing = Math.Max(5, (int)(7 * GUI.Scale))
        };
        int ctrlIconW = Math.Max(30, Math.Min(ctrlRowH, (int)(leftCtrlW * 0.24f)));
        directionalModeSwitch = new GUIButton(
            new RectTransform(new Point(ctrlIconW, ctrlRowH), modeRow.RectTransform),
            string.Empty, style: "SwitchVertical")
        {
            Selected = useDirectionalPing,
            ClickSound = GUISoundType.UISwitch,
            ToolTip = L("trackingmodetip"),
            OnClicked = (button, _) =>
            {
                useDirectionalPing = !useDirectionalPing;
                button.Selected = useDirectionalPing;
                if (GameMain.Client != null)
                {
                    unsentChanges = true;
                    correctionTimer = CorrectionDelay;
                }
                return true;
            }
        };

        int dispBoxW = Math.Max(1, leftCtrlW - ctrlIconW - modeRow.AbsoluteSpacing);
        var modeDisp = CreateDigitalDisplay(modeRow.RectTransform, new Point(dispBoxW, ctrlRowH));
        modeDisp.ToolTip = L("trackingmodetip");
        var modeDispGroup = new GUILayoutGroup(
            new RectTransform(new Vector2(0.92f, 0.86f), modeDisp.RectTransform, Anchor.Center),
            isHorizontal: false)
        {
            Stretch = true
        };
        trackingModeLabel = new GUITextBlock(new RectTransform(new Vector2(1f, 0.56f), modeDispGroup.RectTransform),
            "", AccentGreen, GUIStyle.SubHeadingFont, Alignment.Center)
        {
            AutoScaleHorizontal = true,
            Padding = Vector4.Zero,
            CanBeFocused = false
        };
        trackingModeSubLabel = new GUITextBlock(new RectTransform(new Vector2(1f, 0.44f), modeDispGroup.RectTransform),
            "", TextMuted, GUIStyle.SmallFont, Alignment.Center)
        {
            AutoScaleHorizontal = true,
            Padding = Vector4.Zero,
            CanBeFocused = false
        };

        // Row 2: Sonar Scale Knob + Sonar Scale Display
        var scaleRow = new GUILayoutGroup(
            new RectTransform(new Point(leftCtrlW, ctrlRowH), leftControls.RectTransform),
            isHorizontal: true, childAnchor: Anchor.CenterLeft)
        {
            AbsoluteSpacing = modeRow.AbsoluteSpacing
        };
        scaleKnobView = new GUICustomComponent(
            new RectTransform(new Point(ctrlIconW, ctrlRowH), scaleRow.RectTransform),
            DrawScaleKnob,
            UpdateScaleKnob)
        {
            ToolTip = L("sonarscaleknobtip")
        };

        var scaleDisp = CreateDigitalDisplay(scaleRow.RectTransform, new Point(dispBoxW, ctrlRowH));
        scaleDisp.ToolTip = L("sonarscaleknobtip");
        var scaleDispGroup = new GUILayoutGroup(
            new RectTransform(new Vector2(0.92f, 0.86f), scaleDisp.RectTransform, Anchor.Center),
            isHorizontal: false)
        {
            Stretch = true
        };
        sonarScaleLabel = new GUITextBlock(new RectTransform(new Vector2(1f, 0.56f), scaleDispGroup.RectTransform),
            "", AccentCyan, GUIStyle.SubHeadingFont, Alignment.Center)
        {
            AutoScaleHorizontal = true,
            Padding = Vector4.Zero,
            CanBeFocused = false
        };
        sonarRangeLabel = new GUITextBlock(new RectTransform(new Vector2(1f, 0.44f), scaleDispGroup.RectTransform),
            "", TextMuted, GUIStyle.SmallFont, Alignment.Center)
        {
            AutoScaleHorizontal = true,
            Padding = Vector4.Zero,
            CanBeFocused = false
        };

        // Right half of top control box: Selected Target Info + Open Target Menu button
        selectedTargetBox = new GUIFrame(
            new RectTransform(new Point(rightCtrlW, topRow.Rect.Height), topRow.RectTransform),
            style: null, color: InnerBg)
        {
            OutlineColor = PanelOutline,
            OutlineThickness = 1.5f
        };
        int innerPad = Math.Max(5, (int)(7 * GUI.Scale));
        var selLayout = new GUILayoutGroup(
            new RectTransform(new Point(rightCtrlW - innerPad * 2, topRow.Rect.Height - innerPad * 2),
                selectedTargetBox.RectTransform, Anchor.Center),
            isHorizontal: false)
        {
            AbsoluteSpacing = Math.Max(3, (int)(4 * GUI.Scale))
        };

        int btnH = Math.Max(24, (int)(selLayout.Rect.Height * 0.34f));
        int infoH = Math.Max(1, selLayout.Rect.Height - btnH - selLayout.AbsoluteSpacing);
        var selInfoGroup = new GUILayoutGroup(
            new RectTransform(new Point(selLayout.Rect.Width, infoH), selLayout.RectTransform),
            isHorizontal: false)
        {
            Stretch = true
        };
        selectedTargetHeader = new GUITextBlock(new RectTransform(new Vector2(1f, 0.48f), selInfoGroup.RectTransform),
            L("selecttargetnone"), GUIStyle.TextColorBright, GUIStyle.SmallFont, Alignment.CenterLeft)
        {
            AutoScaleHorizontal = true,
            Padding = Vector4.Zero,
            CanBeFocused = false
        };
        selectedTargetDetails = new GUITextBlock(new RectTransform(new Vector2(1f, 0.52f), selInfoGroup.RectTransform),
            L("selecttargethint"), TextMuted, GUIStyle.SmallFont, Alignment.CenterLeft)
        {
            AutoScaleHorizontal = true,
            Padding = Vector4.Zero,
            CanBeFocused = false
        };

        openTargetMenuButton = new GUIButton(
            new RectTransform(new Point(selLayout.Rect.Width, btnH), selLayout.RectTransform),
            L("opentargetmenu"), style: "GUIButtonSmallFreeScale")
        {
            ToolTip = L("opentargetmenutip"),
            OnClicked = (_, _) =>
            {
                ToggleTargetMenu();
                return true;
            }
        };

        // Bottom area: Circular Sonar Screen + subtle toast bar at the bottom edge
        var sonarContainer = new GUIFrame(
            new RectTransform(new Point(width, sonarAreaH), centerCol.RectTransform),
            style: null);
        int toastH = Math.Max(18, (int)(22 * GUI.Scale));
        int sonarSide = Math.Max(120, Math.Min(width, sonarAreaH - toastH - 4));

        sonarView = new GUICustomComponent(
            new RectTransform(new Point(sonarSide, sonarSide), sonarContainer.RectTransform, Anchor.TopCenter)
            {
                AbsoluteOffset = new Point(0, Math.Max(0, (sonarAreaH - toastH - sonarSide) / 2))
            },
            (spriteBatch, comp) =>
            {
                DrawSonar(spriteBatch, comp.Rect);
                DrawFcsSonarOverlay(spriteBatch, comp.Rect);
            },
            null);

        signalWarningText = new GUITextBlock(
            new RectTransform(new Vector2(0.9f, 0.22f), sonarView.RectTransform, Anchor.Center, Pivot.BottomCenter),
            "", warningColor, GUIStyle.LargeFont, Alignment.Center)
        {
            CanBeFocused = false
        };

        statusToastLabel = new GUITextBlock(
            new RectTransform(new Point(width, toastH), sonarContainer.RectTransform, Anchor.BottomCenter),
            "", AccentCyan, GUIStyle.SmallFont, Alignment.Center)
        {
            AutoScaleHorizontal = true,
            Padding = Vector4.Zero,
            CanBeFocused = false,
            Visible = false
        };
    }

    private void BuildRightColumn(GUILayoutGroup root, int width, int height, int gap)
    {
        var rightCol = new GUILayoutGroup(new RectTransform(new Point(width, height), root.RectTransform), isHorizontal: false)
        {
            AbsoluteSpacing = gap
        };

        int bottomH = Math.Max((int)(88 * GUI.Scale), (int)(height * 0.16f));
        int topH = Math.Max(1, height - bottomH - gap);
        int pad = Math.Max(6, (int)(8 * GUI.Scale));

        // Top: Targets List
        var targetsPanel = CreateFramedPanel(rightCol.RectTransform, new Point(width, topH));
        var targetsLayout = new GUILayoutGroup(
            new RectTransform(new Point(width - pad * 2, topH - pad * 2), targetsPanel.RectTransform, Anchor.Center),
            isHorizontal: false)
        {
            AbsoluteSpacing = Math.Max(4, (int)(6 * GUI.Scale))
        };

        int headerH = Math.Max(22, (int)(28 * GUI.Scale));
        targetsHeaderLabel = new GUITextBlock(
            new RectTransform(new Point(targetsLayout.Rect.Width, headerH), targetsLayout.RectTransform),
            L("targetslist"), GUIStyle.TextColorBright, GUIStyle.SubHeadingFont, Alignment.CenterLeft)
        {
            AutoScaleHorizontal = true,
            Padding = Vector4.Zero,
            CanBeFocused = false
        };

        new GUIFrame(new RectTransform(new Point(targetsLayout.Rect.Width, 2), targetsLayout.RectTransform), style: "HorizontalLine")
        {
            CanBeFocused = false
        };

        int hintH = Math.Max(16, (int)(18 * GUI.Scale));
        new GUITextBlock(new RectTransform(new Point(targetsLayout.Rect.Width, hintH), targetsLayout.RectTransform),
            L("targetslistclickhint"), TextMuted, GUIStyle.SmallFont, Alignment.CenterLeft)
        {
            AutoScaleHorizontal = true,
            Padding = Vector4.Zero,
            CanBeFocused = false
        };

        int listH = Math.Max(1, targetsLayout.Rect.Height - headerH - hintH - 2 - targetsLayout.AbsoluteSpacing * 3);
        targetsList = new GUIListBox(new RectTransform(new Point(targetsLayout.Rect.Width, listH), targetsLayout.RectTransform))
        {
            AutoHideScrollBar = false,
            KeepSpaceForScrollBar = true,
            CurrentSelectMode = GUIListBox.SelectMode.None,
            Spacing = Math.Max(3, (int)(4 * GUI.Scale))
        };

        // Bottom: Open Cross Outpost Strike Menu
        var strikePanel = CreateFramedPanel(rightCol.RectTransform, new Point(width, bottomH));
        crossOutpostMenuButton = new GUIButton(
            new RectTransform(new Point(width - pad * 2, bottomH - pad * 2), strikePanel.RectTransform, Anchor.Center),
            L("opencrossoutpostmenu"), style: "GUIButtonSmallFreeScale")
        {
            ToolTip = L("opencrossoutpostmenutip"),
            OnClicked = (_, _) =>
            {
                ToggleCrossOutpostMenu();
                return true;
            }
        };
        crossOutpostMenuButton.TextBlock.Font = GUIStyle.Font;
        crossOutpostMenuButton.TextBlock.Wrap = true;
        crossOutpostMenuButton.TextBlock.TextAlignment = Alignment.Center;
        crossOutpostMenuButton.TextBlock.TextColor = AccentAmber;
    }

    private static GUIFrame CreateFramedPanel(RectTransform parent, Point size) =>
        new(new RectTransform(size, parent), style: null, color: PanelBg)
        {
            OutlineColor = PanelOutline,
            OutlineThickness = 1.5f
        };

    private static GUIFrame CreateDigitalDisplay(RectTransform parent, Point size) =>
        new(new RectTransform(size, parent), style: null, color: DigitalBg)
        {
            OutlineColor = PanelOutline,
            OutlineThickness = 1.5f
        };

    private void SetSonarZoom(float newZoom)
    {
        float clamped = MathHelper.Clamp(newZoom, MinZoom, MaxZoom);
        if (Math.Abs(clamped - zoom) < 0.001f) { return; }
        zoom = clamped;
        if (zoomSlider != null)
        {
            zoomSlider.BarScroll = MathUtils.InverseLerp(MinZoom, MaxZoom, zoom);
        }
        if (GameMain.Client != null)
        {
            unsentChanges = true;
            correctionTimer = CorrectionDelay;
        }
    }

    private void UpdateScaleKnob(float deltaTime, GUICustomComponent comp)
    {
        bool hovered = comp.Rect.Contains(PlayerInput.MousePosition) &&
                       (GUI.MouseOn == comp || GUI.MouseOn == null);

        if (hovered && PlayerInput.ScrollWheelSpeed != 0)
        {
            SetSonarZoom(zoom + Math.Sign(PlayerInput.ScrollWheelSpeed) * 0.25f);
        }

        if (hovered && PlayerInput.PrimaryMouseButtonDown())
        {
            draggingScaleKnob = true;
            knobDragStartY = PlayerInput.MousePosition.Y;
            knobDragStartZoom = zoom;
        }

        if (draggingScaleKnob)
        {
            if (PlayerInput.PrimaryMouseButtonHeld())
            {
                float dy = knobDragStartY - PlayerInput.MousePosition.Y;
                float sensitivity = (MaxZoom - MinZoom) / Math.Max(60f, 110f * GUI.Scale);
                SetSonarZoom(knobDragStartZoom + dy * sensitivity);
            }
            else
            {
                // Short click without dragging cycles preset zoom steps.
                if (Math.Abs(PlayerInput.MousePosition.Y - knobDragStartY) < 4f)
                {
                    float next = zoom + 0.5f;
                    if (next > MaxZoom + 0.05f) { next = MinZoom; }
                    SetSonarZoom(next);
                }
                draggingScaleKnob = false;
            }
        }
    }

    private void DrawScaleKnob(SpriteBatch spriteBatch, GUICustomComponent comp)
    {
        var rect = comp.Rect;
        float radius = Math.Min(rect.Width, rect.Height) * 0.44f;
        if (radius < 4f) { return; }

        Vector2 knobCenter = rect.Center.ToVector2();
        float t = MathUtils.InverseLerp(MinZoom, MaxZoom, zoom);
        // -225 deg (bottom-left) clockwise to +45 deg (bottom-right) in screen coordinates (+Y down).
        float startAngle = MathHelper.ToRadians(135f);
        float sweepAngle = MathHelper.ToRadians(270f);
        float needleAngle = startAngle + sweepAngle * t;

        bool hovered = rect.Contains(PlayerInput.MousePosition) || draggingScaleKnob;

        // Tick marks around the outer arc.
        const int tickCount = 9;
        for (int i = 0; i < tickCount; i++)
        {
            float frac = i / (float)(tickCount - 1);
            float ang = startAngle + sweepAngle * frac;
            Vector2 dir = new(MathF.Cos(ang), MathF.Sin(ang));
            Color tickColor = frac <= t + 0.01f ? AccentCyan : PanelOutline;
            GUI.DrawLine(spriteBatch, knobCenter + dir * (radius * 0.96f), knobCenter + dir * (radius * 1.15f), tickColor, width: 1.5f);
        }

        // Circular metallic body.
        knobCircleTexture ??= GUI.CreateCircle(48, filled: true);
        float texScale = (radius * 2f) / knobCircleTexture.Width;
        Vector2 origin = new(knobCircleTexture.Width * 0.5f, knobCircleTexture.Height * 0.5f);
        spriteBatch.Draw(knobCircleTexture, knobCenter, null, new Color(48, 62, 64, 255), 0f, origin, texScale, SpriteEffects.None, 0f);
        spriteBatch.Draw(knobCircleTexture, knobCenter, null, hovered ? new Color(36, 48, 50, 255) : new Color(24, 33, 35, 255),
            0f, origin, texScale * 0.84f, SpriteEffects.None, 0f);

        // Glowing indicator needle.
        Vector2 needleDir = new(MathF.Cos(needleAngle), MathF.Sin(needleAngle));
        GUI.DrawLine(spriteBatch, knobCenter + needleDir * (radius * 0.22f), knobCenter + needleDir * (radius * 0.78f),
            hovered ? AccentAmber : AccentCyan, width: Math.Max(2f, 2.5f * GUI.Scale));
    }

    public override void AddToGUIUpdateList(int order = 0)
    {
        if (listsDirty && weaponsList != null && targetsList != null)
        {
            RebuildWeaponsList();
            RebuildTargetsList();
            if (targetMenuFrame is { Visible: true })
            {
                RebuildTargetMenuContent();
            }
            if (crossOutpostFrame is { Visible: true })
            {
                RebuildCrossOutpostMunitionList();
                UpdateCrossOutpostReadout();
            }
            listsDirty = false;
        }

        if (GuiFrame?.GetChild<GUIDragHandle>() is { } handle)
        {
            handle.DragArea = new Rectangle(0, 0, GameMain.GraphicsWidth, GameMain.GraphicsHeight);
        }

        base.AddToGUIUpdateList(order);
    }

    public override void UpdateHUDComponentSpecific(Character character, float deltaTime, Camera cam)
    {
        if (weaponsList == null) { CreateGUI(); }

        // Run authentic Barotrauma Sonar HUD logic (blips, pings, directional drag, mousewheel zoom, sync).
        base.UpdateHUDComponentSpecific(character, deltaTime, cam);

        if (toastTimer > 0f)
        {
            toastTimer -= deltaTime;
            if (toastTimer <= 0f && statusToastLabel != null)
            {
                statusToastLabel.Visible = false;
            }
        }

        listRefreshTimer -= deltaTime;
        if (listRefreshTimer <= 0f)
        {
            listRefreshTimer = RefreshInterval;
            RefreshSnapshots();
        }

        UpdateStaticReadouts();
        HandleSonarInteraction();
        UpdateCrossOutpostMapPanel(deltaTime);
    }

    private void RefreshSnapshots()
    {
        cachedHardpoints = QueryHardpoints();
        cachedTargets = QueryTargets();
        cachedActiveMunitions = QueryActiveMunitions();

        // Clear stale selections if the target or active missile no longer exists.
        if (SelectedTargetId != null && ResolveSelectedTarget(cachedTargets) == null)
        {
            SelectTarget(null);
        }
        if (SelectedActiveMunitionId != null && ResolveSelectedActiveMunition(cachedActiveMunitions) == null)
        {
            SelectActiveMunition(null);
        }

        string weaponsSig = BuildWeaponsSignature();
        string targetsSig = BuildTargetsSignature();
        if (!string.Equals(weaponsSig, lastWeaponsSignature, StringComparison.Ordinal) ||
            !string.Equals(targetsSig, lastTargetsSignature, StringComparison.Ordinal))
        {
            lastWeaponsSignature = weaponsSig;
            lastTargetsSignature = targetsSig;
            listsDirty = true;
        }
        else
        {
            UpdateTargetRowsInPlace();
            if (targetMenuFrame is { Visible: true })
            {
                UpdateTargetMenuInfoInPlace();
            }
        }
    }

    private string BuildWeaponsSignature()
    {
        var sb = new System.Text.StringBuilder(128);
        sb.Append(HasPower ? '1' : '0').Append('|').Append(SelectedTargetId != null ? '1' : '0');
        foreach (var hp in cachedHardpoints)
        {
            sb.Append(';').Append(hp.Id).Append(':').Append(hp.IsOnline ? '1' : '0').Append(':').Append(hp.Name);
            foreach (var m in hp.Munitions)
            {
                sb.Append(',').Append(m.Id).Append(':').Append(m.Count).Append(':').Append(m.IsReady ? '1' : '0')
                  .Append(':').Append(m.StatusText ?? "");
            }
        }
        return sb.ToString();
    }

    private string BuildTargetsSignature()
    {
        var sb = new System.Text.StringBuilder(128);
        sb.Append(SelectedTargetId ?? "").Append('|').Append(SelectedActiveMunitionId ?? "");
        foreach (var t in cachedTargets)
        {
            sb.Append(';').Append(t.Id).Append(':').Append(t.Name).Append(':').Append(t.IsHostile ? '1' : '0');
        }
        return sb.ToString();
    }

    private void UpdateTargetRowsInPlace()
    {
        if (targetRowBindings.Count == 0) { return; }
        Vector2 origin = GetSensorOriginWorld();
        foreach (var target in cachedTargets)
        {
            if (!targetRowBindings.TryGetValue(target.Id, out var binding)) { continue; }
            float distMeters = Vector2.Distance(target.WorldPosition, origin) * Physics.DisplayToRealWorldRatio;
            int bearing = ComputeBearingDegrees(origin, target.WorldPosition);
            binding.SubLine.Text = $"{TargetKindLabel(target.Kind)} · {(int)MathF.Round(distMeters)}m · {bearing:000}°";
            if (binding.DlTag != null)
            {
                int assignedCount = cachedActiveMunitions.Count(m => m.HasDatalink && string.Equals(m.AssignedTargetId, target.Id, StringComparison.Ordinal));
                binding.DlTag.Text = assignedCount > 0 ? $"DL:{assignedCount}" : "";
            }
        }
    }

    private void UpdateStaticReadouts()
    {
        // Power & Sonar status readout
        if (powerStatusLabel != null && sonarStatusLabel != null)
        {
            bool powered = HasPower;
            bool active = CurrentMode == Mode.Active;
            powerStatusLabel.Text = powered ? L("poweronline") : L("poweroffline");
            powerStatusLabel.TextColor = powered ? AccentGreen : AccentRed;
            sonarStatusLabel.Text = active ? L("sonaractive") : L("sonarpassive");
            sonarStatusLabel.TextColor = !powered ? GUIStyle.TextColorDim : (active ? AccentCyan : AccentAmber);
        }

        // Tracking Mode (SRC / TRK) readout
        if (trackingModeLabel != null && trackingModeSubLabel != null)
        {
            if (useDirectionalPing)
            {
                trackingModeLabel.Text = "TRK";
                trackingModeLabel.TextColor = AccentAmber;
                trackingModeSubLabel.Text = L("modedirectional");
            }
            else
            {
                trackingModeLabel.Text = "SRC";
                trackingModeLabel.TextColor = AccentGreen;
                trackingModeSubLabel.Text = L("modenormal");
            }
        }

        // Sonar Scale readout
        if (sonarScaleLabel != null && sonarRangeLabel != null)
        {
            float effectiveRangeMeters = (Range / Math.Max(0.1f, zoom)) * Physics.DisplayToRealWorldRatio;
            sonarScaleLabel.Text = $"{zoom:0.0}x";
            sonarRangeLabel.Text = $"{(int)MathF.Round(effectiveRangeMeters)}m";
        }

        // Selected Target / Retarget Mode readout
        var selectedTarget = ResolveSelectedTarget(cachedTargets);
        var selectedMissile = ResolveSelectedActiveMunition(cachedActiveMunitions);

        if (weaponsHeaderHint != null)
        {
            if (selectedMissile != null)
            {
                weaponsHeaderHint.Text = L("retargetbadge");
                weaponsHeaderHint.TextColor = AccentCyan;
            }
            else if (selectedTarget != null)
            {
                weaponsHeaderHint.Text = L("fireonclicbadge");
                weaponsHeaderHint.TextColor = AccentRed;
            }
            else
            {
                weaponsHeaderHint.Text = "";
            }
        }

        if (selectedTargetHeader != null && selectedTargetDetails != null && selectedTargetBox != null)
        {
            if (selectedMissile != null)
            {
                selectedTargetBox.OutlineColor = AccentCyan;
                selectedTargetHeader.Text = $"{L("retargetmode")}: {selectedMissile.Name}";
                selectedTargetHeader.TextColor = AccentCyan;
                selectedTargetDetails.Text = L("retargethint");
                selectedTargetDetails.TextColor = AccentAmber;
            }
            else if (selectedTarget != null)
            {
                selectedTargetBox.OutlineColor = selectedTarget.IsHostile ? AccentRed : AccentGreen;
                float distMeters = Vector2.Distance(selectedTarget.WorldPosition, GetSensorOriginWorld()) * Physics.DisplayToRealWorldRatio;
                int bearing = ComputeBearingDegrees(GetSensorOriginWorld(), selectedTarget.WorldPosition);
                selectedTargetHeader.Text = $"{L("selecttargetprefix")}: {selectedTarget.Name}";
                selectedTargetHeader.TextColor = GUIStyle.TextColorBright;
                selectedTargetDetails.Text = $"{TargetKindLabel(selectedTarget.Kind)} · {(int)MathF.Round(distMeters)}m · {bearing:000}°";
                selectedTargetDetails.TextColor = selectedTarget.IsHostile ? AccentAmber : AccentGreen;
            }
            else
            {
                selectedTargetBox.OutlineColor = PanelOutline;
                selectedTargetHeader.Text = L("selecttargetnone");
                selectedTargetHeader.TextColor = GUIStyle.TextColorNormal;
                selectedTargetDetails.Text = L("selecttargethint");
                selectedTargetDetails.TextColor = GUIStyle.TextColorDim;
            }
        }

        if (openTargetMenuButton != null)
        {
            openTargetMenuButton.Enabled = selectedTarget != null;
        }

        if (targetsHeaderLabel != null)
        {
            targetsHeaderLabel.Text = $"{L("targetslist")} ({cachedTargets.Count})";
        }
    }

    private void RebuildWeaponsList()
    {
        if (weaponsList == null) { return; }
        float savedScroll = weaponsList.BarScroll;
        weaponsList.ClearChildren();

        if (cachedHardpoints.Count == 0)
        {
            new GUITextBlock(
                new RectTransform(new Vector2(1f, 0f), weaponsList.Content.RectTransform, minSize: new Point(0, (int)(36 * GUI.Scale))),
                L("nohardpoints"), TextMuted, GUIStyle.SmallFont, Alignment.Center)
            {
                Wrap = true,
                CanBeFocused = false
            };
            return;
        }

        var selectedTarget = ResolveSelectedTarget(cachedTargets);
        int hpHeight = Math.Max(26, (int)(30 * GUI.Scale));
        int munHeight = Math.Max(24, (int)(28 * GUI.Scale));
        int indent = Math.Max(10, (int)(14 * GUI.Scale));

        foreach (var hp in cachedHardpoints)
        {
            // Full-width Hardpoint header bar (wider than munition bars below, matching diagram).
            var hpBar = new GUIFrame(
                new RectTransform(new Vector2(1f, 0f), weaponsList.Content.RectTransform, minSize: new Point(0, hpHeight)),
                style: null, color: HardpointHeaderBg)
            {
                OutlineColor = hp.IsOnline ? PanelOutline : AccentRed * 0.7f,
                OutlineThickness = 1f,
                CanBeFocused = false
            };

            // Left status bar accent.
            new GUIFrame(new RectTransform(new Point(Math.Max(3, (int)(4 * GUI.Scale)), hpHeight), hpBar.RectTransform, Anchor.CenterLeft),
                style: null, color: hp.IsOnline ? AccentCyan : AccentRed)
            {
                CanBeFocused = false
            };

            var hpText = new GUITextBlock(
                new RectTransform(new Vector2(0.76f, 1f), hpBar.RectTransform, Anchor.CenterLeft)
                {
                    AbsoluteOffset = new Point((int)(8 * GUI.Scale), 0)
                },
                hp.Name, GUIStyle.TextColorBright, GUIStyle.SmallFont, Alignment.CenterLeft)
            {
                AutoScaleHorizontal = true,
                Padding = Vector4.Zero,
                CanBeFocused = false
            };

            new GUITextBlock(
                new RectTransform(new Vector2(0.22f, 1f), hpBar.RectTransform, Anchor.CenterRight)
                {
                    AbsoluteOffset = new Point((int)(4 * GUI.Scale), 0)
                },
                hp.IsOnline ? L("online") : L("offline"),
                hp.IsOnline ? AccentGreen : AccentRed, GUIStyle.SmallFont, Alignment.CenterRight)
            {
                AutoScaleHorizontal = true,
                Padding = Vector4.Zero,
                CanBeFocused = false
            };

            foreach (var mun in hp.Munitions)
            {
                var capturedHp = hp;
                var capturedMun = mun;
                bool canFireNow = HasPower && hp.IsOnline && mun.IsReady && mun.Count > 0 && selectedTarget != null;

                // Narrower munition bar aligned to left edge with right inset (matches blueprint's nested bar look).
                var rowContainer = new GUIFrame(
                    new RectTransform(new Vector2(1f, 0f), weaponsList.Content.RectTransform, minSize: new Point(0, munHeight)),
                    style: null)
                {
                    CanBeFocused = false
                };

                var munBtn = new GUIButton(
                    new RectTransform(new Vector2(0.90f, 1f), rowContainer.RectTransform, Anchor.CenterLeft)
                    {
                        AbsoluteOffset = new Point(indent / 2, 0)
                    },
                    string.Empty, style: null)
                {
                    Color = canFireNow ? MunitionReadyBg : MunitionRowBg,
                    HoverColor = canFireNow ? new Color(46, 86, 68, 255) : new Color(36, 52, 56, 255),
                    PressedColor = new Color(64, 108, 86, 255),
                    OutlineColor = canFireNow ? AccentGreen * 0.85f : PanelOutline * 0.7f,
                    ToolTip = BuildMunitionTooltip(capturedHp, capturedMun, selectedTarget),
                    OnClicked = (_, _) =>
                    {
                        OnMunitionClicked(capturedHp, capturedMun);
                        return true;
                    }
                };
                munBtn.Frame.OutlineThickness = 1f;

                string badges = "";
                if (mun.HasDatalink) { badges += "[DL] "; }
                if (mun.SupportsCrossOutpostStrike) { badges += "[CO] "; }

                new GUITextBlock(
                    new RectTransform(new Vector2(0.72f, 1f), munBtn.RectTransform, Anchor.CenterLeft)
                    {
                        AbsoluteOffset = new Point((int)(6 * GUI.Scale), 0)
                    },
                    $"{badges}{mun.Name}",
                    mun.IsReady && mun.Count > 0 ? GUIStyle.TextColorNormal : GUIStyle.TextColorDim,
                    GUIStyle.SmallFont, Alignment.CenterLeft)
                {
                    AutoScaleHorizontal = true,
                    Padding = Vector4.Zero,
                    CanBeFocused = false
                };

                string countLabel = mun.MaxCount > 0 ? $"{mun.Count}/{mun.MaxCount}" : $"x{mun.Count}";
                new GUITextBlock(
                    new RectTransform(new Vector2(0.24f, 1f), munBtn.RectTransform, Anchor.CenterRight)
                    {
                        AbsoluteOffset = new Point((int)(6 * GUI.Scale), 0)
                    },
                    mun.StatusText ?? countLabel,
                    canFireNow ? AccentGreen : (mun.Count > 0 ? AccentAmber : AccentRed),
                    GUIStyle.SmallFont, Alignment.CenterRight)
                {
                    AutoScaleHorizontal = true,
                    Padding = Vector4.Zero,
                    CanBeFocused = false
                };
            }
        }

        weaponsList.RecalculateChildren();
        weaponsList.BarScroll = savedScroll;
    }

    private string BuildMunitionTooltip(FcsHardpointEntry hp, FcsMunitionEntry mun, FcsTarget? selectedTarget)
    {
        var lines = new List<string> { $"{hp.Name} — {mun.Name}" };
        if (mun.HasDatalink) { lines.Add(L("datalinkcapable").Value); }
        if (mun.SupportsCrossOutpostStrike)
        {
            lines.Add($"{L("maxstrikepassages")}: {mun.MaxStrikePassages} | {L("passagesperworkshift")}: {mun.PassagesPerWorkshift:0.##}");
        }
        lines.Add(selectedTarget != null
            ? $"{L("clicktofireat")}: {selectedTarget.Name}"
            : L("selecttargetfirst").Value);
        return string.Join("\n", lines);
    }

    private void OnMunitionClicked(FcsHardpointEntry hardpoint, FcsMunitionEntry munition)
    {
        if (!HasPower)
        {
            ShowToast(L("poweroffline").Value, AccentRed);
            return;
        }
        if (!hardpoint.IsOnline || !munition.IsReady || munition.Count <= 0)
        {
            ShowToast(L("munitionnotready").Value, AccentAmber);
            return;
        }
        var target = ResolveSelectedTarget(cachedTargets);
        if (target == null)
        {
            ShowToast(L("selecttargetfirst").Value, AccentAmber);
            return;
        }

        var result = RequestAttack(hardpoint, munition, target);
        if (result.Success)
        {
            string msg = string.IsNullOrEmpty(result.Message)
                ? $"{L("launchedprefix")}: {munition.Name} -> {target.Name}"
                : result.Message;
            ShowToast(msg, AccentGreen);
        }
        else
        {
            ShowToast(string.IsNullOrEmpty(result.Message) ? L("launchfailed").Value : result.Message, AccentRed);
        }
        listsDirty = true;
    }

    private void RebuildTargetsList()
    {
        if (targetsList == null) { return; }
        float savedScroll = targetsList.BarScroll;
        targetsList.ClearChildren();
        targetRowBindings.Clear();

        if (cachedTargets.Count == 0)
        {
            new GUITextBlock(
                new RectTransform(new Vector2(1f, 0f), targetsList.Content.RectTransform, minSize: new Point(0, (int)(36 * GUI.Scale))),
                L("notargets"), TextMuted, GUIStyle.SmallFont, Alignment.Center)
            {
                Wrap = true,
                CanBeFocused = false
            };
            return;
        }

        Vector2 origin = GetSensorOriginWorld();
        int rowH = Math.Max(34, (int)(40 * GUI.Scale));
        bool retargetMode = ResolveSelectedActiveMunition(cachedActiveMunitions) != null;

        foreach (var target in cachedTargets)
        {
            var captured = target;
            bool isSelected = string.Equals(target.Id, SelectedTargetId, StringComparison.Ordinal);
            int assignedCount = cachedActiveMunitions.Count(m => m.HasDatalink && string.Equals(m.AssignedTargetId, target.Id, StringComparison.Ordinal));
            float distMeters = Vector2.Distance(target.WorldPosition, origin) * Physics.DisplayToRealWorldRatio;
            int bearing = ComputeBearingDegrees(origin, target.WorldPosition);

            var rowBtn = new GUIButton(
                new RectTransform(new Vector2(1f, 0f), targetsList.Content.RectTransform, minSize: new Point(0, rowH)),
                string.Empty, style: null)
            {
                Color = isSelected ? TargetSelectedBg : MunitionRowBg,
                HoverColor = retargetMode ? new Color(34, 72, 78, 255) : new Color(36, 52, 56, 255),
                PressedColor = new Color(50, 78, 82, 255),
                OutlineColor = isSelected ? (target.IsHostile ? AccentRed : AccentGreen) : PanelOutline * 0.7f,
                ToolTip = retargetMode ? L("clicktoretarget") : L("targetslistclickhint"),
                OnClicked = (_, _) =>
                {
                    OnTargetListRowClicked(captured);
                    return true;
                }
            };
            rowBtn.Frame.OutlineThickness = isSelected ? 1.5f : 1f;

            // Left hostility indicator bar.
            new GUIFrame(new RectTransform(new Point(Math.Max(3, (int)(4 * GUI.Scale)), rowH), rowBtn.RectTransform, Anchor.CenterLeft),
                style: null, color: target.IsHostile ? AccentRed : AccentGreen)
            {
                CanBeFocused = false
            };

            var col = new GUILayoutGroup(
                new RectTransform(new Vector2(0.92f, 0.9f), rowBtn.RectTransform, Anchor.Center)
                {
                    AbsoluteOffset = new Point((int)(3 * GUI.Scale), 0)
                },
                isHorizontal: false)
            {
                Stretch = true,
                CanBeFocused = false
            };

            var topLine = new GUILayoutGroup(new RectTransform(new Vector2(1f, 0.52f), col.RectTransform), isHorizontal: true)
            {
                CanBeFocused = false
            };
            new GUITextBlock(new RectTransform(new Vector2(0.76f, 1f), topLine.RectTransform),
                target.Name, GUIStyle.TextColorBright, GUIStyle.SmallFont, Alignment.CenterLeft)
            {
                AutoScaleHorizontal = true,
                Padding = Vector4.Zero,
                CanBeFocused = false
            };
            var dlTag = new GUITextBlock(new RectTransform(new Vector2(0.24f, 1f), topLine.RectTransform),
                assignedCount > 0 ? $"DL:{assignedCount}" : "", AccentCyan, GUIStyle.SmallFont, Alignment.CenterRight)
            {
                AutoScaleHorizontal = true,
                Padding = Vector4.Zero,
                CanBeFocused = false
            };

            var subLine = new GUITextBlock(new RectTransform(new Vector2(1f, 0.48f), col.RectTransform),
                $"{TargetKindLabel(target.Kind)} · {(int)MathF.Round(distMeters)}m · {bearing:000}°",
                TextMuted, GUIStyle.SmallFont, Alignment.CenterLeft)
            {
                AutoScaleHorizontal = true,
                Padding = Vector4.Zero,
                CanBeFocused = false
            };
            targetRowBindings[target.Id] = (subLine, dlTag);
        }

        targetsList.RecalculateChildren();
        targetsList.BarScroll = savedScroll;
    }

    private void OnTargetListRowClicked(FcsTarget target)
    {
        var activeMissile = ResolveSelectedActiveMunition(cachedActiveMunitions);
        if (activeMissile != null)
        {
            CommitDatalinkRetarget(activeMissile, target);
            return;
        }

        SelectTarget(target);
        OpenTargetMenu();
        listsDirty = true;
    }

    private void CommitDatalinkRetarget(FcsActiveMunition missile, FcsTarget newTarget)
    {
        var result = RequestRetarget(missile, newTarget);
        if (result.Success)
        {
            string msg = string.IsNullOrEmpty(result.Message)
                ? $"{L("retargetedprefix")}: {missile.Name} -> {newTarget.Name}"
                : result.Message;
            ShowToast(msg, AccentCyan);
            SelectActiveMunition(null);
            SelectTarget(newTarget);
        }
        else
        {
            ShowToast(string.IsNullOrEmpty(result.Message) ? L("retargetfailed").Value : result.Message, AccentRed);
        }
        listsDirty = true;
    }

    private Vector2 GetEffectiveTransducerCenter()
    {
        Vector2 transducerCenter = GetTransducerPos();
        if (item.Submarine != null && !DetectSubmarineWalls)
        {
            transducerCenter += DisplayOffset;
        }
        return transducerCenter;
    }

    private Vector2 WorldToSonarScreen(Vector2 worldPos)
    {
        Vector2 rel = (worldPos - GetEffectiveTransducerCenter()) * DisplayScale;
        rel.Y = -rel.Y;
        return center + rel;
    }

    private bool IsInsideSonarCircle(Vector2 screenPos, float margin = 1.0f) =>
        Vector2.DistanceSquared(screenPos, center) <= (DisplayRadius * margin) * (DisplayRadius * margin);

    private bool IsOverlayBlockingSonar()
    {
        Vector2 mouse = PlayerInput.MousePosition;
        if (targetMenuFrame is { Visible: true } && targetMenuFrame.Rect.Contains(mouse)) { return true; }
        if (crossOutpostFrame is { Visible: true } && crossOutpostFrame.Rect.Contains(mouse)) { return true; }
        return false;
    }

    private void HandleSonarInteraction()
    {
        hoveredTargetId = null;
        hoveredMunitionId = null;

        if (sonarView == null || DisplayRadius <= 1f || IsOverlayBlockingSonar()) { return; }

        Vector2 mouse = PlayerInput.MousePosition;
        if (!sonarView.Rect.Contains(mouse)) { return; }

        // Right-click cancels active datalink retarget mode.
        if (PlayerInput.SecondaryMouseButtonClicked() && SelectedActiveMunitionId != null)
        {
            SelectActiveMunition(null);
            ShowToast(L("retargetcancelled").Value, GUIStyle.TextColorDim);
            listsDirty = true;
            return;
        }

        // Do not steal clicks from the directional ping drag ring.
        if (pingDragDirection != null || (useDirectionalPing && MouseInDirectionalPingRing(sonarView.Rect, true)))
        {
            return;
        }

        float hitRadius = SonarHitRadiusPx * GUI.Scale;
        float hitRadiusSqr = hitRadius * hitRadius;

        FcsActiveMunition? closestMunition = null;
        float closestMunDistSqr = hitRadiusSqr;
        foreach (var mun in cachedActiveMunitions)
        {
            Vector2 sp = WorldToSonarScreen(mun.WorldPosition);
            if (!IsInsideSonarCircle(sp, 1.02f)) { continue; }
            float d2 = Vector2.DistanceSquared(mouse, sp);
            if (d2 < closestMunDistSqr)
            {
                closestMunDistSqr = d2;
                closestMunition = mun;
            }
        }

        FcsTarget? closestTarget = null;
        float closestTargetDistSqr = hitRadiusSqr;
        foreach (var t in cachedTargets)
        {
            Vector2 sp = WorldToSonarScreen(t.WorldPosition);
            if (!IsInsideSonarCircle(sp, 1.02f)) { continue; }
            float d2 = Vector2.DistanceSquared(mouse, sp);
            if (d2 < closestTargetDistSqr)
            {
                closestTargetDistSqr = d2;
                closestTarget = t;
            }
        }

        var selectedMissile = ResolveSelectedActiveMunition(cachedActiveMunitions);

        // When retargeting a datalink missile, prioritize hovering/clicking targets.
        if (selectedMissile != null)
        {
            hoveredTargetId = closestTarget?.Id;
            if (hoveredTargetId == null) { hoveredMunitionId = closestMunition?.Id; }
        }
        else
        {
            if (closestMunition != null && (closestTarget == null || closestMunDistSqr <= closestTargetDistSqr))
            {
                hoveredMunitionId = closestMunition.Id;
            }
            else
            {
                hoveredTargetId = closestTarget?.Id;
            }
        }

        if (!PlayerInput.PrimaryMouseButtonClicked()) { return; }

        if (selectedMissile != null)
        {
            if (closestTarget != null)
            {
                CommitDatalinkRetarget(selectedMissile, closestTarget);
            }
            else if (closestMunition != null && closestMunition.HasDatalink)
            {
                SelectActiveMunition(closestMunition);
                ShowToast($"{L("retargetmode")}: {closestMunition.Name}", AccentCyan);
                listsDirty = true;
            }
            else
            {
                SelectActiveMunition(null);
                listsDirty = true;
            }
            return;
        }

        if (hoveredMunitionId != null && closestMunition != null)
        {
            if (closestMunition.HasDatalink)
            {
                SelectActiveMunition(closestMunition);
                ShowToast($"{L("retargetmode")}: {closestMunition.Name}", AccentCyan);
                listsDirty = true;
            }
            else
            {
                ShowToast(L("nodatalink").Value, AccentAmber);
            }
            return;
        }

        if (closestTarget != null)
        {
            SelectTarget(closestTarget);
            listsDirty = true;
        }
    }

    private void DrawFcsSonarOverlay(SpriteBatch spriteBatch, Rectangle rect)
    {
        if (DisplayRadius <= 1f || DisplayScale <= 0f) { return; }

        var targetLookup = new Dictionary<string, FcsTarget>(StringComparer.Ordinal);
        foreach (var t in cachedTargets) { targetLookup[t.Id] = t; }

        // 1. Draw tracking lines for in-flight munitions with datalink.
        foreach (var mun in cachedActiveMunitions)
        {
            Vector2 munPos = WorldToSonarScreen(mun.WorldPosition);
            if (!IsInsideSonarCircle(munPos, 1.05f)) { continue; }

            bool isSelectedMissile = string.Equals(mun.Id, SelectedActiveMunitionId, StringComparison.Ordinal);
            bool isHoveredMissile = string.Equals(mun.Id, hoveredMunitionId, StringComparison.Ordinal);

            if (mun.HasDatalink)
            {
                Vector2? destWorld = mun.AssignedTargetWorldPosition;
                if (!string.IsNullOrEmpty(mun.AssignedTargetId) && targetLookup.TryGetValue(mun.AssignedTargetId, out var assigned))
                {
                    destWorld = assigned.WorldPosition;
                }

                if (destWorld.HasValue)
                {
                    Vector2 targetScreen = ClampToSonarCircle(WorldToSonarScreen(destWorld.Value), 0.98f);
                    Color lineColor = isSelectedMissile ? AccentAmber : AccentCyan * 0.82f;
                    DrawDashedLine(spriteBatch, munPos, targetScreen, lineColor, width: isSelectedMissile ? 2.2f : 1.6f, dashLen: 8f, gapLen: 5f);
                }
            }

            // Draw missile diamond marker.
            Color munColor = mun.HasDatalink
                ? (isSelectedMissile ? AccentAmber : AccentCyan)
                : GUIStyle.TextColorNormal;
            float size = (isSelectedMissile || isHoveredMissile ? 7f : 5.5f) * GUI.Scale;
            DrawDiamond(spriteBatch, munPos, size, munColor, thickness: isSelectedMissile ? 2.2f : 1.5f);

            if (isSelectedMissile || isHoveredMissile)
            {
                string tag = mun.HasDatalink ? $"[DL] {mun.Name}" : mun.Name;
                GUI.DrawString(spriteBatch, munPos + new Vector2(size + 4f, -8f), tag, munColor, Color.Black * 0.75f, 2, GUIStyle.SmallFont);
            }
        }

        // 2. Draw interactive target markers & selection reticles.
        foreach (var t in cachedTargets)
        {
            Vector2 pos = WorldToSonarScreen(t.WorldPosition);
            if (!IsInsideSonarCircle(pos, 1.0f)) { continue; }

            bool isSelected = string.Equals(t.Id, SelectedTargetId, StringComparison.Ordinal);
            bool isHovered = string.Equals(t.Id, hoveredTargetId, StringComparison.Ordinal);
            Color baseColor = t.IsHostile ? AccentRed : AccentGreen;

            float boxHalf = (isSelected ? 10f : (isHovered ? 8.5f : 6.5f)) * GUI.Scale;
            DrawCornerBrackets(spriteBatch, pos, boxHalf, isSelected ? AccentAmber : baseColor, thickness: isSelected ? 2.2f : 1.5f);

            if (isSelected || isHovered)
            {
                float distMeters = Vector2.Distance(t.WorldPosition, GetSensorOriginWorld()) * Physics.DisplayToRealWorldRatio;
                string label = $"{t.Name} ({(int)MathF.Round(distMeters)}m)";
                GUI.DrawString(spriteBatch, pos + new Vector2(boxHalf + 5f, -8f), label,
                    isSelected ? AccentAmber : baseColor, Color.Black * 0.8f, 2, GUIStyle.SmallFont);
            }
        }

        // 3. If in Datalink Retarget Mode, draw live dashed guidance preview line from selected missile to hovered target or cursor.
        var selectedMissile = ResolveSelectedActiveMunition(cachedActiveMunitions);
        if (selectedMissile != null)
        {
            Vector2 missileScreen = ClampToSonarCircle(WorldToSonarScreen(selectedMissile.WorldPosition), 0.98f);
            Vector2 aimScreen = PlayerInput.MousePosition;
            if (!string.IsNullOrEmpty(hoveredTargetId) && targetLookup.TryGetValue(hoveredTargetId, out var hoverTarget))
            {
                aimScreen = ClampToSonarCircle(WorldToSonarScreen(hoverTarget.WorldPosition), 0.98f);
            }
            else
            {
                aimScreen = ClampToSonarCircle(aimScreen, 0.98f);
            }
            DrawDashedLine(spriteBatch, missileScreen, aimScreen, AccentAmber * 0.9f, width: 2f, dashLen: 6f, gapLen: 4f);
        }
    }

    private Vector2 ClampToSonarCircle(Vector2 screenPos, float radiusFactor)
    {
        Vector2 delta = screenPos - center;
        float maxR = DisplayRadius * radiusFactor;
        float lenSqr = delta.LengthSquared();
        if (lenSqr <= maxR * maxR || lenSqr < 0.001f) { return screenPos; }
        return center + delta * (maxR / MathF.Sqrt(lenSqr));
    }

    private static void DrawDashedLine(SpriteBatch spriteBatch, Vector2 start, Vector2 end, Color color, float width, float dashLen, float gapLen)
    {
        Vector2 delta = end - start;
        float total = delta.Length();
        if (total < 1f) { return; }
        Vector2 dir = delta / total;
        float step = dashLen + gapLen;
        for (float d = 0f; d < total; d += step)
        {
            float segEnd = Math.Min(total, d + dashLen);
            GUI.DrawLine(spriteBatch, start + dir * d, start + dir * segEnd, color, width: width);
        }
    }

    private static void DrawDiamond(SpriteBatch spriteBatch, Vector2 c, float r, Color color, float thickness)
    {
        Vector2 top = new(c.X, c.Y - r);
        Vector2 right = new(c.X + r, c.Y);
        Vector2 bottom = new(c.X, c.Y + r);
        Vector2 left = new(c.X - r, c.Y);
        GUI.DrawLine(spriteBatch, top, right, color, width: thickness);
        GUI.DrawLine(spriteBatch, right, bottom, color, width: thickness);
        GUI.DrawLine(spriteBatch, bottom, left, color, width: thickness);
        GUI.DrawLine(spriteBatch, left, top, color, width: thickness);
    }

    private static void DrawCornerBrackets(SpriteBatch spriteBatch, Vector2 c, float r, Color color, float thickness)
    {
        float arm = Math.Max(3f, r * 0.48f);
        // Top-left
        GUI.DrawLine(spriteBatch, new Vector2(c.X - r, c.Y - r), new Vector2(c.X - r + arm, c.Y - r), color, width: thickness);
        GUI.DrawLine(spriteBatch, new Vector2(c.X - r, c.Y - r), new Vector2(c.X - r, c.Y - r + arm), color, width: thickness);
        // Top-right
        GUI.DrawLine(spriteBatch, new Vector2(c.X + r, c.Y - r), new Vector2(c.X + r - arm, c.Y - r), color, width: thickness);
        GUI.DrawLine(spriteBatch, new Vector2(c.X + r, c.Y - r), new Vector2(c.X + r, c.Y - r + arm), color, width: thickness);
        // Bottom-left
        GUI.DrawLine(spriteBatch, new Vector2(c.X - r, c.Y + r), new Vector2(c.X - r + arm, c.Y + r), color, width: thickness);
        GUI.DrawLine(spriteBatch, new Vector2(c.X - r, c.Y + r), new Vector2(c.X - r, c.Y + r - arm), color, width: thickness);
        // Bottom-right
        GUI.DrawLine(spriteBatch, new Vector2(c.X + r, c.Y + r), new Vector2(c.X + r - arm, c.Y + r), color, width: thickness);
        GUI.DrawLine(spriteBatch, new Vector2(c.X + r, c.Y + r), new Vector2(c.X + r, c.Y + r - arm), color, width: thickness);
    }

    private static int ComputeBearingDegrees(Vector2 origin, Vector2 target)
    {
        Vector2 d = target - origin;
        // 0° = up (north), clockwise 0..359
        float deg = MathHelper.ToDegrees(MathF.Atan2(d.X, d.Y));
        int rounded = (int)MathF.Round(deg) % 360;
        return rounded < 0 ? rounded + 360 : rounded;
    }

    private string TargetKindLabel(FcsTargetKind kind) => kind switch
    {
        FcsTargetKind.Creature => L("kind.creature").Value,
        FcsTargetKind.Submarine => L("kind.submarine").Value,
        FcsTargetKind.Structure => L("kind.structure").Value,
        FcsTargetKind.Outpost => L("kind.outpost").Value,
        FcsTargetKind.Beacon => L("kind.beacon").Value,
        FcsTargetKind.Munition => L("kind.munition").Value,
        FcsTargetKind.Coordinate => L("kind.coordinate").Value,
        _ => L("kind.unknown").Value
    };
}
