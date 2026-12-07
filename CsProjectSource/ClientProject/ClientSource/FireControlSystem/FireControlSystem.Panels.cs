using Microsoft.Xna.Framework.Graphics;

namespace VCE_FCS;

public partial class FireControlSystem
{
    // Target Menu sub-panel.
    private GUIFrame? targetMenuFrame;
    private GUITextBlock? targetMenuTitle;
    private GUITextBlock? targetMenuInfo;
    private GUIListBox? targetMenuActionList;

    // Cross-Outpost Strike sub-panel.
    private GUIFrame? crossOutpostFrame;
    private GUICustomComponent? strikeMapView;
    private GUIListBox? strikeMunitionList;
    private GUITextBlock? strikeOriginLabel;
    private GUITextBlock? strikeDestLabel;
    private GUITextBlock? strikePassagesLabel;
    private GUITextBlock? strikeSpeedLabel;
    private GUITextBlock? strikeLimitLabel;
    private GUITextBlock? strikeEtaLabel;
    private GUITextBlock? strikeWarningLabel;
    private GUIButton? strikeLaunchButton;

    // Cross-Outpost map state.
    private IReadOnlyList<FcsMapNode> cachedMapNodes = [];
    private IReadOnlyList<FcsMapEdge> cachedMapEdges = [];
    private Dictionary<string, string> cachedMapParents = new(StringComparer.Ordinal);
    private string? cachedMapOriginId;
    private string? selectedStrikeNodeId;
    private string? hoveredStrikeNodeId;
    private string? selectedStrikeHardpointId;
    private string? selectedStrikeMunitionId;
    private Vector2 strikeMapPan = Vector2.Zero;
    private float strikeMapZoom = 0.55f;
    private bool strikeMapInitialized;
    private bool draggingStrikeMap;
    private Vector2 strikeMapDragStartMouse;
    private Vector2 strikeMapDragStartPan;

    private void ToggleTargetMenu()
    {
        if (targetMenuFrame is { Visible: true })
        {
            targetMenuFrame.Visible = false;
            return;
        }
        OpenTargetMenu();
    }

    private void OpenTargetMenu()
    {
        if (GuiFrame == null) { return; }
        if (ResolveSelectedTarget(cachedTargets) == null)
        {
            ShowToast(L("selecttargetfirst").Value, AccentAmber);
            return;
        }
        if (crossOutpostFrame != null) { crossOutpostFrame.Visible = false; }
        EnsureTargetMenuCreated();
        targetMenuFrame!.Visible = true;
        targetMenuFrame.RectTransform.SetAsLastChild();
        RebuildTargetMenuContent();
    }

    private void EnsureTargetMenuCreated()
    {
        if (targetMenuFrame != null || GuiFrame == null) { return; }

        int w = Math.Max((int)(380 * GUI.Scale), (int)(GuiFrame.Rect.Width * 0.36f));
        int h = Math.Max((int)(340 * GUI.Scale), (int)(GuiFrame.Rect.Height * 0.58f));
        int gap = Math.Max(6, (int)(8 * GUI.Scale));
        int sideInset = Math.Max(8, GUIStyle.ItemFrameMargin.X / 2);
        int topInset = GUIStyle.ItemFrameTopBarHeight + gap;

        targetMenuFrame = new GUIFrame(
            new RectTransform(new Point(w, h), GuiFrame.RectTransform, Anchor.Center),
            style: "ItemUI")
        {
            Visible = false
        };

        var backing = new GUIFrame(
            new RectTransform(new Point(w - sideInset * 2, h - topInset - sideInset), targetMenuFrame.RectTransform)
            {
                AbsoluteOffset = new Point(sideInset, topInset)
            },
            style: null, color: new Color(15, 22, 24, 248))
        {
            CanBeFocused = false
        };

        int innerPad = Math.Max(6, (int)(8 * GUI.Scale));
        var layout = new GUILayoutGroup(
            new RectTransform(new Point(backing.Rect.Width - innerPad * 2, backing.Rect.Height - innerPad * 2), backing.RectTransform, Anchor.Center),
            isHorizontal: false)
        {
            AbsoluteSpacing = gap
        };

        int headerH = Math.Max(26, (int)(30 * GUI.Scale));
        int closeBtnW = Math.Max(36, (int)(44 * GUI.Scale));
        var headerRow = new GUILayoutGroup(
            new RectTransform(new Point(layout.Rect.Width, headerH), layout.RectTransform),
            isHorizontal: true, childAnchor: Anchor.CenterLeft)
        {
            AbsoluteSpacing = gap
        };
        targetMenuTitle = new GUITextBlock(new RectTransform(new Point(layout.Rect.Width - closeBtnW - gap, headerH), headerRow.RectTransform),
            L("targetmenu"), GUIStyle.TextColorBright, GUIStyle.SubHeadingFont, Alignment.CenterLeft)
        {
            AutoScaleHorizontal = true,
            Padding = Vector4.Zero,
            CanBeFocused = false
        };
        new GUIButton(new RectTransform(new Point(closeBtnW, headerH), headerRow.RectTransform), "×", style: "GUIButtonSmallFreeScale")
        {
            OnClicked = (_, _) => { targetMenuFrame.Visible = false; return true; }
        };

        int infoH = Math.Max(78, (int)(92 * GUI.Scale));
        var infoBox = new GUIFrame(
            new RectTransform(new Point(layout.Rect.Width, infoH), layout.RectTransform),
            style: null, color: InnerBg)
        {
            OutlineColor = PanelOutline,
            OutlineThickness = 1f
        };
        targetMenuInfo = new GUITextBlock(
            new RectTransform(new Vector2(0.94f, 0.92f), infoBox.RectTransform, Anchor.Center),
            "", GUIStyle.TextColorNormal, GUIStyle.SmallFont, Alignment.TopLeft)
        {
            Wrap = true,
            Padding = Vector4.Zero,
            CanBeFocused = false
        };

        int listH = Math.Max(1, layout.Rect.Height - headerH - infoH - gap * 2);
        targetMenuActionList = new GUIListBox(new RectTransform(new Point(layout.Rect.Width, listH), layout.RectTransform))
        {
            AutoHideScrollBar = false,
            KeepSpaceForScrollBar = true,
            CurrentSelectMode = GUIListBox.SelectMode.None,
            Spacing = Math.Max(4, (int)(5 * GUI.Scale))
        };

        AddSubWindowTopBar(targetMenuFrame, w);
    }

    private void UpdateTargetMenuInfoInPlace()
    {
        if (targetMenuInfo == null || targetMenuTitle == null) { return; }
        var target = ResolveSelectedTarget(cachedTargets);
        if (target == null)
        {
            if (targetMenuFrame != null) { targetMenuFrame.Visible = false; }
            return;
        }
        Vector2 origin = GetSensorOriginWorld();
        float distMeters = Vector2.Distance(target.WorldPosition, origin) * Physics.DisplayToRealWorldRatio;
        int bearing = ComputeBearingDegrees(origin, target.WorldPosition);
        float speedMs = target.Velocity.Length() * Physics.DisplayToRealWorldRatio;

        targetMenuTitle.Text = $"{L("targetmenu")}: {target.Name}";
        var infoLines = new List<string>
        {
            $"{L("targettype")}: {TargetKindLabel(target.Kind)} ({(target.IsHostile ? L("hostile") : L("friendly"))})",
            $"{L("targetrange")}: {(int)MathF.Round(distMeters)}m   |   {L("targetbearing")}: {bearing:000}°",
            $"{L("targetspeed")}: {speedMs:0.0} m/s"
        };
        if (!string.IsNullOrEmpty(target.Details))
        {
            infoLines.Add($"{L("targetdetails")}: {target.Details}");
        }
        targetMenuInfo.Text = string.Join("\n", infoLines);
    }

    private void RebuildTargetMenuContent()
    {
        if (targetMenuFrame == null || targetMenuInfo == null || targetMenuActionList == null || targetMenuTitle == null) { return; }

        var target = ResolveSelectedTarget(cachedTargets);
        if (target == null)
        {
            targetMenuFrame.Visible = false;
            return;
        }

        UpdateTargetMenuInfoInPlace();

        float savedScroll = targetMenuActionList.BarScroll;
        targetMenuActionList.ClearChildren();

        int sectionH = Math.Max(22, (int)(24 * GUI.Scale));
        int btnH = Math.Max(28, (int)(32 * GUI.Scale));

        // Section 1: Launch Munition at this target.
        new GUITextBlock(
            new RectTransform(new Vector2(1f, 0f), targetMenuActionList.Content.RectTransform, minSize: new Point(0, sectionH)),
            L("sectionattack"), AccentAmber, GUIStyle.SmallFont, Alignment.CenterLeft)
        {
            CanBeFocused = false
        };

        bool anyWeapon = false;
        foreach (var hp in cachedHardpoints)
        {
            foreach (var mun in hp.Munitions)
            {
                anyWeapon = true;
                var capturedHp = hp;
                var capturedMun = mun;
                bool canFire = HasPower && hp.IsOnline && mun.IsReady && mun.Count > 0;
                var btn = new GUIButton(
                    new RectTransform(new Vector2(1f, 0f), targetMenuActionList.Content.RectTransform, minSize: new Point(0, btnH)),
                    $"{hp.Name} · {mun.Name} (x{mun.Count})", style: "GUIButtonSmallFreeScale")
                {
                    Enabled = canFire,
                    OnClicked = (_, _) =>
                    {
                        OnMunitionClicked(capturedHp, capturedMun);
                        return true;
                    }
                };
                btn.TextBlock.AutoScaleHorizontal = true;
            }
        }
        if (!anyWeapon)
        {
            new GUITextBlock(
                new RectTransform(new Vector2(1f, 0f), targetMenuActionList.Content.RectTransform, minSize: new Point(0, sectionH)),
                L("nohardpoints"), GUIStyle.TextColorDim, GUIStyle.SmallFont, Alignment.CenterLeft)
            {
                CanBeFocused = false
            };
        }

        // Section 2: Reassign in-flight datalink munitions to this target.
        new GUITextBlock(
            new RectTransform(new Vector2(1f, 0f), targetMenuActionList.Content.RectTransform, minSize: new Point(0, sectionH)),
            L("sectionretarget"), AccentCyan, GUIStyle.SmallFont, Alignment.CenterLeft)
        {
            CanBeFocused = false
        };

        var datalinkMunitions = cachedActiveMunitions.Where(m => m.HasDatalink).ToArray();
        if (datalinkMunitions.Length == 0)
        {
            new GUITextBlock(
                new RectTransform(new Vector2(1f, 0f), targetMenuActionList.Content.RectTransform, minSize: new Point(0, sectionH)),
                L("nodatalinkmunitions"), GUIStyle.TextColorDim, GUIStyle.SmallFont, Alignment.CenterLeft)
            {
                CanBeFocused = false
            };
        }
        else
        {
            foreach (var activeMun in datalinkMunitions)
            {
                var capturedActive = activeMun;
                bool alreadyAssigned = string.Equals(activeMun.AssignedTargetId, target.Id, StringComparison.Ordinal);
                string label = alreadyAssigned
                    ? $"[DL] {activeMun.Name} ({L("trackingthis")})"
                    : $"[DL] {activeMun.Name} -> {L("retargetaction")}";
                var btn = new GUIButton(
                    new RectTransform(new Vector2(1f, 0f), targetMenuActionList.Content.RectTransform, minSize: new Point(0, btnH)),
                    label, style: "GUIButtonSmallFreeScale")
                {
                    Enabled = !alreadyAssigned && HasPower,
                    OnClicked = (_, _) =>
                    {
                        CommitDatalinkRetarget(capturedActive, target);
                        return true;
                    }
                };
                btn.TextBlock.AutoScaleHorizontal = true;
            }
        }

        targetMenuActionList.RecalculateChildren();
        targetMenuActionList.BarScroll = savedScroll;
    }

    // -------------------------------------------------------------------------
    // Cross-Outpost Strike Selection Panel (跨航道哨站打击选择面板)
    // -------------------------------------------------------------------------

    private void ToggleCrossOutpostMenu()
    {
        if (crossOutpostFrame is { Visible: true })
        {
            crossOutpostFrame.Visible = false;
            return;
        }
        OpenCrossOutpostMenu();
    }

    private void OpenCrossOutpostMenu()
    {
        if (GuiFrame == null) { return; }
        if (targetMenuFrame != null) { targetMenuFrame.Visible = false; }
        EnsureCrossOutpostMenuCreated();
        RefreshStrikeMapData();
        crossOutpostFrame!.Visible = true;
        crossOutpostFrame.RectTransform.SetAsLastChild();
        RebuildCrossOutpostMunitionList();
        UpdateCrossOutpostReadout();
    }

    private void RefreshStrikeMapData()
    {
        (cachedMapNodes, cachedMapEdges, cachedMapParents, cachedMapOriginId) = BuildStrikeMapGraph();
        if (!strikeMapInitialized)
        {
            CenterStrikeMapOnOrigin();
            strikeMapInitialized = true;
        }
        if (selectedStrikeNodeId != null && !cachedMapNodes.Any(n => string.Equals(n.Id, selectedStrikeNodeId, StringComparison.Ordinal)))
        {
            selectedStrikeNodeId = null;
        }
    }

    private void CenterStrikeMapOnOrigin()
    {
        var origin = cachedMapNodes.FirstOrDefault(n => n.IsCurrent) ?? cachedMapNodes.FirstOrDefault();
        if (origin != null)
        {
            strikeMapPan = -origin.MapPosition;
        }
    }

    private void EnsureCrossOutpostMenuCreated()
    {
        if (crossOutpostFrame != null || GuiFrame == null) { return; }

        int w = Math.Max((int)(780 * GUI.Scale), (int)(GuiFrame.Rect.Width * 0.90f));
        int h = Math.Max((int)(480 * GUI.Scale), (int)(GuiFrame.Rect.Height * 0.86f));
        int gap = Math.Max(6, (int)(9 * GUI.Scale));
        int sideInset = Math.Max(8, GUIStyle.ItemFrameMargin.X / 2);
        int topInset = GUIStyle.ItemFrameTopBarHeight + gap;

        crossOutpostFrame = new GUIFrame(
            new RectTransform(new Point(w, h), GuiFrame.RectTransform, Anchor.Center),
            style: "ItemUI")
        {
            Visible = false
        };

        var backing = new GUIFrame(
            new RectTransform(new Point(w - sideInset * 2, h - topInset - sideInset), crossOutpostFrame.RectTransform)
            {
                AbsoluteOffset = new Point(sideInset, topInset)
            },
            style: null, color: new Color(15, 22, 24, 248))
        {
            CanBeFocused = false
        };

        int rootPad = Math.Max(6, (int)(8 * GUI.Scale));
        var root = new GUILayoutGroup(
            new RectTransform(new Point(backing.Rect.Width - rootPad * 2, backing.Rect.Height - rootPad * 2), backing.RectTransform, Anchor.Center),
            isHorizontal: false)
        {
            AbsoluteSpacing = gap
        };

        int headerH = Math.Max(26, (int)(30 * GUI.Scale));
        int closeW = Math.Max(44, (int)(54 * GUI.Scale));
        int centerBtnW = Math.Max(110, (int)(136 * GUI.Scale));
        int titleW = Math.Max(1, root.Rect.Width - closeW - centerBtnW - gap * 2);
        var headerRow = new GUILayoutGroup(
            new RectTransform(new Point(root.Rect.Width, headerH), root.RectTransform),
            isHorizontal: true, childAnchor: Anchor.CenterLeft)
        {
            AbsoluteSpacing = gap
        };
        new GUITextBlock(new RectTransform(new Point(titleW, headerH), headerRow.RectTransform),
            L("crossoutposttitle"), AccentAmber, GUIStyle.SubHeadingFont, Alignment.CenterLeft)
        {
            AutoScaleHorizontal = true,
            Padding = Vector4.Zero,
            CanBeFocused = false
        };
        new GUIButton(new RectTransform(new Point(centerBtnW, headerH), headerRow.RectTransform),
            L("centermap"), style: "GUIButtonSmallFreeScale")
        {
            OnClicked = (_, _) => { CenterStrikeMapOnOrigin(); return true; }
        };
        new GUIButton(new RectTransform(new Point(closeW, headerH), headerRow.RectTransform),
            "×", style: "GUIButtonSmallFreeScale")
        {
            OnClicked = (_, _) => { crossOutpostFrame.Visible = false; return true; }
        };

        int bodyH = Math.Max(1, root.Rect.Height - headerH - gap);
        var bodyRow = new GUILayoutGroup(
            new RectTransform(new Point(root.Rect.Width, bodyH), root.RectTransform),
            isHorizontal: true)
        {
            AbsoluteSpacing = gap
        };

        int mapW = (int)(bodyRow.Rect.Width * 0.60f);
        int sideW = Math.Max(1, bodyRow.Rect.Width - mapW - gap);

        // Left: Interactive Destination Map
        var mapPanel = CreateFramedPanel(bodyRow.RectTransform, new Point(mapW, bodyH));
        int pad = Math.Max(6, (int)(8 * GUI.Scale));
        var mapLayout = new GUILayoutGroup(
            new RectTransform(new Point(mapW - pad * 2, bodyH - pad * 2), mapPanel.RectTransform, Anchor.Center),
            isHorizontal: false)
        {
            AbsoluteSpacing = Math.Max(4, (int)(5 * GUI.Scale))
        };
        int mapHeaderH = Math.Max(20, (int)(22 * GUI.Scale));
        new GUITextBlock(new RectTransform(new Point(mapLayout.Rect.Width, mapHeaderH), mapLayout.RectTransform),
            L("mapselecthint"), GUIStyle.TextColorNormal, GUIStyle.SmallFont, Alignment.CenterLeft)
        {
            AutoScaleHorizontal = true,
            Padding = Vector4.Zero,
            CanBeFocused = false
        };

        int mapCanvasH = Math.Max(1, mapLayout.Rect.Height - mapHeaderH - mapLayout.AbsoluteSpacing);
        var mapBorder = new GUIFrame(
            new RectTransform(new Point(mapLayout.Rect.Width, mapCanvasH), mapLayout.RectTransform),
            style: null, color: InnerBg)
        {
            OutlineColor = PanelOutline,
            OutlineThickness = 1f
        };
        strikeMapView = new GUICustomComponent(
            new RectTransform(Vector2.One, mapBorder.RectTransform, Anchor.Center),
            DrawStrikeMap,
            null);

        // Right: Munition Selection + ETA Calculation + Limit Check + Launch Button
        var sidePanel = CreateFramedPanel(bodyRow.RectTransform, new Point(sideW, bodyH));
        var sideLayout = new GUILayoutGroup(
            new RectTransform(new Point(sideW - pad * 2, bodyH - pad * 2), sidePanel.RectTransform, Anchor.Center),
            isHorizontal: false)
        {
            AbsoluteSpacing = Math.Max(5, (int)(6 * GUI.Scale))
        };

        int munHeaderH = Math.Max(20, (int)(22 * GUI.Scale));
        new GUITextBlock(new RectTransform(new Point(sideLayout.Rect.Width, munHeaderH), sideLayout.RectTransform),
            L("selectstrikemunition"), GUIStyle.TextColorBright, GUIStyle.SmallFont, Alignment.CenterLeft)
        {
            AutoScaleHorizontal = true,
            Padding = Vector4.Zero,
            CanBeFocused = false
        };

        int munListH = Math.Max(80, (int)(sideLayout.Rect.Height * 0.36f));
        strikeMunitionList = new GUIListBox(new RectTransform(new Point(sideLayout.Rect.Width, munListH), sideLayout.RectTransform))
        {
            AutoHideScrollBar = false,
            KeepSpaceForScrollBar = true,
            CurrentSelectMode = GUIListBox.SelectMode.None,
            Spacing = Math.Max(3, (int)(4 * GUI.Scale))
        };

        int btnRowH = Math.Max(32, (int)(36 * GUI.Scale));
        int calcH = Math.Max(110, sideLayout.Rect.Height - munHeaderH - munListH - btnRowH - sideLayout.AbsoluteSpacing * 3);
        var calcBox = new GUIFrame(
            new RectTransform(new Point(sideLayout.Rect.Width, calcH), sideLayout.RectTransform),
            style: null, color: InnerBg)
        {
            OutlineColor = PanelOutline,
            OutlineThickness = 1f
        };
        var calcLayout = new GUILayoutGroup(
            new RectTransform(new Vector2(0.94f, 0.92f), calcBox.RectTransform, Anchor.Center),
            isHorizontal: false)
        {
            Stretch = true
        };

        strikeOriginLabel = StrikeTelemetryRow(calcLayout, GUIStyle.TextColorNormal);
        strikeDestLabel = StrikeTelemetryRow(calcLayout, GUIStyle.TextColorBright);
        strikePassagesLabel = StrikeTelemetryRow(calcLayout, AccentCyan);
        strikeSpeedLabel = StrikeTelemetryRow(calcLayout, GUIStyle.TextColorNormal);
        strikeLimitLabel = StrikeTelemetryRow(calcLayout, AccentGreen);
        strikeEtaLabel = StrikeTelemetryRow(calcLayout, AccentAmber, GUIStyle.Font);
        strikeWarningLabel = StrikeTelemetryRow(calcLayout, AccentRed);

        var actionRow = new GUILayoutGroup(
            new RectTransform(new Point(sideLayout.Rect.Width, btnRowH), sideLayout.RectTransform),
            isHorizontal: true)
        {
            AbsoluteSpacing = gap
        };
        int launchBtnW = (int)((sideLayout.Rect.Width - gap) * 0.68f);
        int closeBtnW = Math.Max(1, sideLayout.Rect.Width - gap - launchBtnW);
        strikeLaunchButton = new GUIButton(
            new RectTransform(new Point(launchBtnW, btnRowH), actionRow.RectTransform),
            L("launchcrossoutpost"), style: "GUIButtonSmallFreeScale")
        {
            OnClicked = (_, _) =>
            {
                CommitCrossOutpostStrike();
                return true;
            }
        };
        new GUIButton(
            new RectTransform(new Point(closeBtnW, btnRowH), actionRow.RectTransform),
            L("close"), style: "GUIButtonSmallFreeScale")
        {
            OnClicked = (_, _) => { crossOutpostFrame.Visible = false; return true; }
        };

        AddSubWindowTopBar(crossOutpostFrame, w);
    }

    private static void AddSubWindowTopBar(GUIFrame window, int width)
    {
        bool locked = false;
        var dragHandle = new GUIDragHandle(
            new RectTransform(new Point(width, (int)GUIStyle.ItemFrameTopBarHeight), window.RectTransform, Anchor.TopLeft),
            window.RectTransform, style: null)
        {
            DragArea = new Rectangle(0, 0, GameMain.GraphicsWidth, GameMain.GraphicsHeight)
        };

        int iconHeight = Math.Max(4, GUIStyle.ItemFrameMargin.Y / 4);
        var dragIcon = new GUIImage(
            new RectTransform(new Point(width, iconHeight), dragHandle.RectTransform, Anchor.TopCenter)
            {
                AbsoluteOffset = new Point(0, iconHeight / 2)
            },
            style: "GUIDragIndicatorHorizontal")
        {
            CanBeFocused = false
        };
        dragIcon.RectTransform.MinSize = new Point(0, iconHeight);

        int buttonHeight = Math.Max(16, (int)(GUIStyle.ItemFrameMargin.Y * 0.4f));
        new GUIButton(
            new RectTransform(new Point(buttonHeight), dragHandle.RectTransform, Anchor.TopLeft)
            {
                AbsoluteOffset = new Point(buttonHeight / 4),
                MinSize = new Point(buttonHeight)
            },
            style: "GUIButtonSettings")
        {
            OnClicked = (_, _) =>
            {
                GUIContextMenu.CreateContextMenu(
                    new ContextMenuOption("item.resetuiposition", isEnabled: true, onSelected: () =>
                    {
                        window.RectTransform.ScreenSpaceOffset = Point.Zero;
                    }),
                    new ContextMenuOption(TextManager.Get(locked ? "item.unlockuiposition" : "item.lockuiposition"), isEnabled: true, onSelected: () =>
                    {
                        locked = !locked;
                        dragHandle.Enabled = !locked;
                    }));
                return true;
            }
        };
    }

    private static GUITextBlock StrikeTelemetryRow(GUILayoutGroup parent, Color color, GUIFont? font = null) =>
        new(new RectTransform(new Vector2(1f, 0.14f), parent.RectTransform), "", color, font ?? GUIStyle.SmallFont, Alignment.CenterLeft)
        {
            AutoScaleHorizontal = true,
            Padding = Vector4.Zero,
            CanBeFocused = false
        };

    private (FcsHardpointEntry Hardpoint, FcsMunitionEntry Munition)? ResolveSelectedStrikeMunition()
    {
        if (string.IsNullOrEmpty(selectedStrikeHardpointId) || string.IsNullOrEmpty(selectedStrikeMunitionId))
        {
            return null;
        }
        foreach (var hp in cachedHardpoints)
        {
            if (!string.Equals(hp.Id, selectedStrikeHardpointId, StringComparison.Ordinal)) { continue; }
            foreach (var mun in hp.Munitions)
            {
                if (mun.SupportsCrossOutpostStrike && string.Equals(mun.Id, selectedStrikeMunitionId, StringComparison.Ordinal))
                {
                    return (hp, mun);
                }
            }
        }
        return null;
    }

    private void RebuildCrossOutpostMunitionList()
    {
        if (strikeMunitionList == null) { return; }
        float savedScroll = strikeMunitionList.BarScroll;
        strikeMunitionList.ClearChildren();

        var candidates = new List<(FcsHardpointEntry Hp, FcsMunitionEntry Mun)>();
        foreach (var hp in cachedHardpoints)
        {
            foreach (var mun in hp.Munitions)
            {
                if (mun.SupportsCrossOutpostStrike)
                {
                    candidates.Add((hp, mun));
                }
            }
        }

        if (candidates.Count == 0)
        {
            selectedStrikeHardpointId = null;
            selectedStrikeMunitionId = null;
            new GUITextBlock(
                new RectTransform(new Vector2(1f, 0f), strikeMunitionList.Content.RectTransform, minSize: new Point(0, (int)(44 * GUI.Scale))),
                L("nostrikemunitions"), TextMuted, GUIStyle.SmallFont, Alignment.Center)
            {
                Wrap = true,
                CanBeFocused = false
            };
            return;
        }

        // Auto-select first available cross-outpost munition if current selection is missing.
        if (ResolveSelectedStrikeMunition() == null)
        {
            selectedStrikeHardpointId = candidates[0].Hp.Id;
            selectedStrikeMunitionId = candidates[0].Mun.Id;
        }

        int rowH = Math.Max(40, (int)(46 * GUI.Scale));
        foreach (var (hp, mun) in candidates)
        {
            var capturedHp = hp;
            var capturedMun = mun;
            bool selected = string.Equals(hp.Id, selectedStrikeHardpointId, StringComparison.Ordinal) &&
                            string.Equals(mun.Id, selectedStrikeMunitionId, StringComparison.Ordinal);

            var btn = new GUIButton(
                new RectTransform(new Vector2(1f, 0f), strikeMunitionList.Content.RectTransform, minSize: new Point(0, rowH)),
                string.Empty, style: null)
            {
                Color = selected ? TargetSelectedBg : MunitionRowBg,
                HoverColor = new Color(36, 54, 58, 255),
                PressedColor = new Color(48, 76, 80, 255),
                OutlineColor = selected ? AccentAmber : PanelOutline * 0.7f,
                OnClicked = (_, _) =>
                {
                    selectedStrikeHardpointId = capturedHp.Id;
                    selectedStrikeMunitionId = capturedMun.Id;
                    RebuildCrossOutpostMunitionList();
                    UpdateCrossOutpostReadout();
                    return true;
                }
            };
            btn.Frame.OutlineThickness = selected ? 1.5f : 1f;

            var col = new GUILayoutGroup(new RectTransform(new Vector2(0.94f, 0.90f), btn.RectTransform, Anchor.Center), isHorizontal: false)
            {
                Stretch = true,
                CanBeFocused = false
            };
            new GUITextBlock(new RectTransform(new Vector2(1f, 0.52f), col.RectTransform),
                $"{mun.Name} ({hp.Name}) · x{mun.Count}",
                mun.IsReady && mun.Count > 0 ? GUIStyle.TextColorBright : GUIStyle.TextColorDim,
                GUIStyle.SmallFont, Alignment.CenterLeft)
            {
                AutoScaleHorizontal = true,
                Padding = Vector4.Zero,
                CanBeFocused = false
            };
            new GUITextBlock(new RectTransform(new Vector2(1f, 0.48f), col.RectTransform),
                $"{L("maxrangeabbr")}: {mun.MaxStrikePassages} | {L("speedabbr")}: {mun.PassagesPerWorkshift:0.##}/ws",
                AccentCyan, GUIStyle.SmallFont, Alignment.CenterLeft)
            {
                AutoScaleHorizontal = true,
                Padding = Vector4.Zero,
                CanBeFocused = false
            };
        }

        strikeMunitionList.RecalculateChildren();
        strikeMunitionList.BarScroll = savedScroll;
    }

    private void UpdateCrossOutpostReadout()
    {
        if (strikeOriginLabel == null || strikeDestLabel == null || strikePassagesLabel == null ||
            strikeSpeedLabel == null || strikeLimitLabel == null || strikeEtaLabel == null ||
            strikeWarningLabel == null || strikeLaunchButton == null)
        {
            return;
        }

        var origin = cachedMapNodes.FirstOrDefault(n => n.IsCurrent);
        var dest = selectedStrikeNodeId != null
            ? cachedMapNodes.FirstOrDefault(n => string.Equals(n.Id, selectedStrikeNodeId, StringComparison.Ordinal))
            : null;
        var chosen = ResolveSelectedStrikeMunition();

        strikeOriginLabel.Text = $"{L("origin")}: {origin?.Name ?? L("none").Value}";
        strikeDestLabel.Text = $"{L("destination")}: {dest?.Name ?? L("selectonmap").Value}";

        int passages = dest?.PassagesFromCurrent ?? -1;
        strikePassagesLabel.Text = passages > 0
            ? $"{L("targetpassages")}: {passages}"
            : $"{L("targetpassages")}: --";

        if (chosen == null)
        {
            strikeSpeedLabel.Text = $"{L("passagesperworkshift")}: --";
            strikeLimitLabel.Text = $"{L("maxstrikepassages")}: --";
            strikeLimitLabel.TextColor = GUIStyle.TextColorDim;
            strikeEtaLabel.Text = $"{L("eta")}: --";
            strikeWarningLabel.Text = L("nostrikemunitions").Value;
            strikeLaunchButton.Enabled = false;
            return;
        }

        var (hp, mun) = chosen.Value;
        var estimate = FcsCrossOutpostMath.Evaluate(passages, mun.MaxStrikePassages, mun.PassagesPerWorkshift);

        strikeSpeedLabel.Text = $"{L("passagesperworkshift")}: {mun.PassagesPerWorkshift:0.##}";
        strikeLimitLabel.Text = passages > 0
            ? $"{L("maxstrikepassages")}: {passages} / {mun.MaxStrikePassages}"
            : $"{L("maxstrikepassages")}: {mun.MaxStrikePassages}";
        strikeLimitLabel.TextColor = passages <= 0 ? GUIStyle.TextColorNormal : (estimate.WithinRangeLimit ? AccentGreen : AccentRed);

        if (dest == null || dest.IsCurrent)
        {
            strikeEtaLabel.Text = $"{L("eta")}: --";
            strikeWarningLabel.Text = L("selectdestinationhint").Value;
            strikeWarningLabel.TextColor = GUIStyle.TextColorDim;
            strikeLaunchButton.Enabled = false;
            return;
        }

        if (!estimate.IsReachable)
        {
            strikeEtaLabel.Text = $"{L("eta")}: --";
            strikeWarningLabel.Text = L("unreachable").Value;
            strikeWarningLabel.TextColor = AccentRed;
            strikeLaunchButton.Enabled = false;
            return;
        }

        if (!estimate.WithinRangeLimit)
        {
            strikeEtaLabel.Text = $"{L("eta")}: --";
            strikeWarningLabel.Text = $"{L("exceedsmaxpassages")} ({passages} > {mun.MaxStrikePassages})";
            strikeWarningLabel.TextColor = AccentRed;
            strikeLaunchButton.Enabled = false;
            return;
        }

        if (mun.PassagesPerWorkshift <= 0f)
        {
            strikeEtaLabel.Text = $"{L("eta")}: --";
            strikeWarningLabel.Text = L("invalidspeed").Value;
            strikeWarningLabel.TextColor = AccentRed;
            strikeLaunchButton.Enabled = false;
            return;
        }

        strikeEtaLabel.Text = $"{L("eta")}: {estimate.EstimatedWorkshifts:0.##} {L("workshifts")}";
        if (!HasPower)
        {
            strikeWarningLabel.Text = L("poweroffline").Value;
            strikeWarningLabel.TextColor = AccentRed;
            strikeLaunchButton.Enabled = false;
        }
        else if (!hp.IsOnline || !mun.IsReady || mun.Count <= 0)
        {
            strikeWarningLabel.Text = L("munitionnotready").Value;
            strikeWarningLabel.TextColor = AccentAmber;
            strikeLaunchButton.Enabled = false;
        }
        else
        {
            strikeWarningLabel.Text = L("strikeready").Value;
            strikeWarningLabel.TextColor = AccentGreen;
            strikeLaunchButton.Enabled = true;
        }
    }

    private void CommitCrossOutpostStrike()
    {
        var chosen = ResolveSelectedStrikeMunition();
        var dest = selectedStrikeNodeId != null
            ? cachedMapNodes.FirstOrDefault(n => string.Equals(n.Id, selectedStrikeNodeId, StringComparison.Ordinal))
            : null;
        if (chosen == null || dest == null) { return; }

        var (hp, mun) = chosen.Value;
        var estimate = FcsCrossOutpostMath.Evaluate(dest.PassagesFromCurrent, mun.MaxStrikePassages, mun.PassagesPerWorkshift);
        if (!estimate.CanLaunch || !HasPower || !hp.IsOnline || !mun.IsReady || mun.Count <= 0) { return; }

        var request = new FcsCrossOutpostStrikeRequest(hp.Id, mun.Id, dest, estimate.TargetPassages, estimate.EstimatedWorkshifts);
        var result = RequestCrossOutpostStrike(request);
        if (result.Success)
        {
            string msg = string.IsNullOrEmpty(result.Message)
                ? $"{L("strikelaunched")}: {mun.Name} -> {dest.Name} ({estimate.EstimatedWorkshifts:0.##} {L("workshifts")})"
                : result.Message;
            ShowToast(msg, AccentGreen);
            crossOutpostFrame!.Visible = false;
        }
        else
        {
            ShowToast(string.IsNullOrEmpty(result.Message) ? L("launchfailed").Value : result.Message, AccentRed);
        }
        listsDirty = true;
    }

    private Vector2 MapToScreen(Vector2 mapPos, Rectangle rect) =>
        rect.Center.ToVector2() + (mapPos + strikeMapPan) * strikeMapZoom;

    private void UpdateCrossOutpostMapPanel(float deltaTime)
    {
        if (crossOutpostFrame is not { Visible: true } || strikeMapView == null) { return; }

        var rect = strikeMapView.Rect;
        Vector2 mouse = PlayerInput.MousePosition;
        bool inside = rect.Contains(mouse);
        hoveredStrikeNodeId = null;

        if (inside && PlayerInput.ScrollWheelSpeed != 0)
        {
            float factor = PlayerInput.ScrollWheelSpeed > 0 ? 1.15f : 1f / 1.15f;
            strikeMapZoom = MathHelper.Clamp(strikeMapZoom * factor, 0.12f, 2.5f);
        }

        // Hit-test location nodes.
        if (inside && !draggingStrikeMap)
        {
            float hitR = Math.Max(14f, 16f * GUI.Scale);
            float bestD2 = hitR * hitR;
            foreach (var node in cachedMapNodes)
            {
                Vector2 sp = MapToScreen(node.MapPosition, rect);
                float d2 = Vector2.DistanceSquared(mouse, sp);
                if (d2 < bestD2)
                {
                    bestD2 = d2;
                    hoveredStrikeNodeId = node.Id;
                }
            }
        }

        if (inside && (PlayerInput.MidButtonDown() || PlayerInput.SecondaryMouseButtonDown() ||
                       (PlayerInput.PrimaryMouseButtonDown() && hoveredStrikeNodeId == null)))
        {
            draggingStrikeMap = true;
            strikeMapDragStartMouse = mouse;
            strikeMapDragStartPan = strikeMapPan;
        }

        if (draggingStrikeMap)
        {
            if (PlayerInput.MidButtonHeld() || PlayerInput.SecondaryMouseButtonHeld() || PlayerInput.PrimaryMouseButtonHeld())
            {
                strikeMapPan = strikeMapDragStartPan + (mouse - strikeMapDragStartMouse) / Math.Max(0.05f, strikeMapZoom);
            }
            else
            {
                draggingStrikeMap = false;
            }
        }
        else if (inside && PlayerInput.PrimaryMouseButtonClicked() && hoveredStrikeNodeId != null)
        {
            var clicked = cachedMapNodes.FirstOrDefault(n => string.Equals(n.Id, hoveredStrikeNodeId, StringComparison.Ordinal));
            if (clicked != null && !clicked.IsCurrent)
            {
                selectedStrikeNodeId = clicked.Id;
                UpdateCrossOutpostReadout();
            }
        }
    }

    private void DrawStrikeMap(SpriteBatch spriteBatch, GUICustomComponent comp)
    {
        var rect = comp.Rect;
        Rectangle prevScissor = GameMain.Instance.GraphicsDevice.ScissorRectangle;
        spriteBatch.End();
        spriteBatch.GraphicsDevice.ScissorRectangle = Rectangle.Intersect(prevScissor, rect);
        spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.NonPremultiplied, GUI.SamplerState, null, GameMain.ScissorTestEnable);

        try
        {
            // Subtle tactical radar chart grid.
            int gridStep = Math.Max(28, (int)(48 * GUI.Scale));
            Color gridColor = new(34, 52, 54, 90);
            for (int x = rect.X + gridStep; x < rect.Right; x += gridStep)
            {
                GUI.DrawLine(spriteBatch, new Vector2(x, rect.Y), new Vector2(x, rect.Bottom), gridColor, width: 1f);
            }
            for (int y = rect.Y + gridStep; y < rect.Bottom; y += gridStep)
            {
                GUI.DrawLine(spriteBatch, new Vector2(rect.X, y), new Vector2(rect.Right, y), gridColor, width: 1f);
            }

            if (cachedMapNodes.Count == 0)
            {
                string empty = L("nocampaignmap").Value;
                Vector2 sz = GUIStyle.Font.MeasureString(empty);
                GUI.DrawString(spriteBatch, rect.Center.ToVector2() - sz * 0.5f, empty, TextMuted, font: GUIStyle.Font);
                return;
            }

            var nodeById = new Dictionary<string, FcsMapNode>(StringComparer.Ordinal);
            foreach (var n in cachedMapNodes) { nodeById[n.Id] = n; }

            var chosenMun = ResolveSelectedStrikeMunition()?.Munition;
            int maxPassages = chosenMun?.MaxStrikePassages ?? 0;

            // Compute highlighted route edge set from origin to selected destination.
            var routeEdges = new HashSet<(string, string)>();
            if (!string.IsNullOrEmpty(cachedMapOriginId) && !string.IsNullOrEmpty(selectedStrikeNodeId))
            {
                var path = FcsCrossOutpostMath.ReconstructPath(cachedMapOriginId, selectedStrikeNodeId, cachedMapParents);
                for (int i = 0; i + 1 < path.Count; i++)
                {
                    routeEdges.Add((path[i], path[i + 1]));
                    routeEdges.Add((path[i + 1], path[i]));
                }
            }

            bool routeWithinRange = selectedStrikeNodeId != null &&
                                    nodeById.TryGetValue(selectedStrikeNodeId, out var destNode) &&
                                    destNode.PassagesFromCurrent > 0 &&
                                    destNode.PassagesFromCurrent <= maxPassages;

            // 1. Draw passages (edges).
            foreach (var edge in cachedMapEdges)
            {
                if (!nodeById.TryGetValue(edge.FromId, out var a) || !nodeById.TryGetValue(edge.ToId, out var b)) { continue; }
                Vector2 pa = MapToScreen(a.MapPosition, rect);
                Vector2 pb = MapToScreen(b.MapPosition, rect);
                bool onRoute = routeEdges.Contains((edge.FromId, edge.ToId));
                Color edgeColor = onRoute
                    ? (routeWithinRange ? AccentAmber : AccentRed)
                    : (edge.IsLocked ? AccentRed * 0.35f : (edge.IsPassed ? AccentCyan * 0.45f : PanelOutline * 0.65f));
                GUI.DrawLine(spriteBatch, pa, pb, edgeColor, width: onRoute ? 3f : 1.5f);
            }

            // 2. Draw outpost / location nodes.
            knobCircleTexture ??= GUI.CreateCircle(48, filled: true);
            Vector2 texOrigin = new(knobCircleTexture.Width * 0.5f, knobCircleTexture.Height * 0.5f);

            foreach (var node in cachedMapNodes)
            {
                Vector2 sp = MapToScreen(node.MapPosition, rect);
                if (sp.X < rect.X - 40 || sp.X > rect.Right + 40 || sp.Y < rect.Y - 40 || sp.Y > rect.Bottom + 40) { continue; }

                bool isSelected = string.Equals(node.Id, selectedStrikeNodeId, StringComparison.Ordinal);
                bool isHovered = string.Equals(node.Id, hoveredStrikeNodeId, StringComparison.Ordinal);
                bool inRange = !node.IsCurrent && node.PassagesFromCurrent > 0 && maxPassages > 0 && node.PassagesFromCurrent <= maxPassages;

                Color nodeColor = node.IsCurrent
                    ? AccentCyan
                    : (isSelected ? (inRange ? AccentAmber : AccentRed)
                        : (inRange ? AccentGreen : (node.PassagesFromCurrent > 0 ? new Color(130, 86, 86, 220) : GUIStyle.TextColorDim)));

                float radius = (node.IsCurrent ? 9f : (isSelected || isHovered ? 8.5f : (node.IsOutpost ? 6.5f : 4.5f))) * GUI.Scale;
                float scale = (radius * 2f) / knobCircleTexture.Width;
                spriteBatch.Draw(knobCircleTexture, sp, null, nodeColor, 0f, texOrigin, scale, SpriteEffects.None, 0f);

                if (node.IsCurrent || isSelected || isHovered)
                {
                    DrawCornerBrackets(spriteBatch, sp, radius + 4f * GUI.Scale, nodeColor, thickness: 1.8f);
                }

                if (node.IsCurrent || isSelected || isHovered || (node.IsOutpost && strikeMapZoom >= 0.45f))
                {
                    string distTag = node.IsCurrent
                        ? L("origin").Value
                        : (node.PassagesFromCurrent > 0 ? $"{node.PassagesFromCurrent}P" : "×");
                    string caption = $"{node.Name} [{distTag}]";
                    GUI.DrawString(spriteBatch, sp + new Vector2(radius + 5f, -7f), caption,
                        isSelected || isHovered || node.IsCurrent ? GUIStyle.TextColorBright : GUIStyle.TextColorNormal * 0.85f,
                        Color.Black * 0.78f, 2, GUIStyle.SmallFont);
                }
            }
        }
        finally
        {
            spriteBatch.End();
            spriteBatch.GraphicsDevice.ScissorRectangle = prevScissor;
            spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.NonPremultiplied, GUI.SamplerState, null, GameMain.ScissorTestEnable);
        }
    }
}
