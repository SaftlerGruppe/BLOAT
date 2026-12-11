using Barotrauma;
using EngineerExpanded.Core;
using EngineerExpanded.Manual;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace EngineerExpanded.UI;

/// <summary>
/// The reader of the Engineer's Field Manual: an open book with two paper pages, a contents page, and
/// previous and next buttons. It opens when the local player uses the book and reads only local data
/// (<see cref="ManualPages"/> and the texts), so it needs no network traffic and no Junction Box nearby.
/// The first spread is the title page and the contents; each later spread shows two pages of the table.
/// </summary>
public static class FieldManualReader
{
    // Ink and paper. The interface colours of the game are made for dark panels and are too pale for paper.
    // Written with a black pen that is running out, and with a pencil where it did not matter.
    private static readonly Color Ink = new(34, 30, 38);
    private static readonly Color Pencil = new(96, 90, 84);
    // The graphite of drawn lines. They are several faint strokes over each other, so the colour is dark.
    private static readonly Color Lead = new(44, 42, 48);
    private static readonly Color PaperFallback = new(224, 211, 174);
    private static readonly Color PageEdge = new(168, 148, 108);
    // A cover that has been in a toolbox for years: faded, with the card showing at the rubbed corners.
    private static readonly Color Cover = new(98, 58, 16);
    private static readonly Color CoverDark = new(46, 26, 8);
    private static readonly Color CoverLight = new(150, 96, 34);
    private static readonly Color CoverScuff = new(176, 160, 128);
    private static readonly Color ToolBlue = new(28, 78, 128);
    private static readonly Color TipAmber = new(158, 118, 8);
    private static readonly Color WarningRed = new(170, 30, 24);

    private const int PaperWidth = 512;
    private const int PaperHeight = 640;

    private static GUIFrame? frame;
    private static GUIFrame? leftHolder;
    private static GUIFrame? rightHolder;
    private static GUIButton? previousButton;
    private static GUIButton? nextButton;
    private static Rectangle bookArea;
    private static Rectangle leftPageArea;
    private static Rectangle rightPageArea;

    private static int spread;
    private static bool needsBookInHand;
    private static bool readKeyWasHeld;
    private static Point builtForResolution;

    private static Sprite? paperLeft;
    private static Sprite? paperRight;
    private static bool paperLoadAttempted;

    public static bool IsOpen => frame != null;

    private static int SpreadCount => 1 + (ManualPages.Pages.Length + 1) / 2;

    /// <summary>
    /// Opens the manual when the player presses the aim key with the book in the hands, which is how a vanilla
    /// book is read, and closes it on a press beside the open book. The use key does the same. The reader
    /// watches the keys itself, each frame, instead of patching the game's <c>Item.Use</c>: the key state
    /// already leaves out presses in menus.
    /// </summary>
    private static void WatchReadKeys()
    {
        Character? character = Character.Controlled;
        bool held = character != null && (character.IsKeyDown(InputType.Aim) || character.IsKeyDown(InputType.Use));
        bool pressed = held && !readKeyWasHeld;
        readKeyWasHeld = held;

        // A press on the book's pages or buttons, or on any other interface, is not a use of the book.
        if (!pressed || GUI.MouseOn != null || GUI.InputBlockingMenuOpen || !HoldsManual(character)) { return; }

        if (IsOpen)
        {
            Close();
        }
        else
        {
            Open(needsBook: true);
        }
    }

    /// <param name="needsBook">Close the reader when the player no longer holds the book.</param>
    /// <param name="pageId">The page to open at, or null for the title page.</param>
    public static void Open(bool needsBook, string? pageId = null)
    {
        Close(playSound: false);
        needsBookInHand = needsBook;
        Build();
        int pageIndex = pageId == null ? -1 : ManualPages.IndexOf(pageId);
        ShowSpread(pageIndex < 0 ? 0 : SpreadOfPage(pageIndex));
        SoundPlayer.PlayUISound(GUISoundType.Select);
    }

    public static void Close() => Close(playSound: true);

    private static void Close(bool playSound)
    {
        if (frame == null) { return; }

        frame.RectTransform.Parent = null;
        frame = null;
        leftHolder = null;
        rightHolder = null;
        previousButton = null;
        nextButton = null;
        if (playSound) { SoundPlayer.PlayUISound(GUISoundType.Select); }
    }

    /// <summary>Removes the reader and frees its texture, for a round's end and for unloading the plugin.</summary>
    public static void Dispose()
    {
        Close(playSound: false);
        paperLeft?.Remove();
        paperRight?.Remove();
        paperLeft = null;
        paperRight = null;
        paperLoadAttempted = false;
        ManualHand.Dispose();
    }

    /// <summary>Escape closes the manual instead of opening the pause menu.</summary>
    public static bool HandleEscapeKey()
    {
        if (!IsOpen) { return false; }
        Close();
        return true;
    }

    /// <summary>Called by the game while it collects the interface of a running round.</summary>
    public static void AddToGuiUpdateList(GameMode gameMode)
    {
        WatchReadKeys();
        if (frame == null) { return; }

        if (needsBookInHand && !HoldsManual(Character.Controlled))
        {
            Close();
            return;
        }

        // The layout is in pixels: build it again when the window changes size.
        if (builtForResolution != new Point(GameMain.GraphicsWidth, GameMain.GraphicsHeight))
        {
            int current = spread;
            bool needsBook = needsBookInHand;
            Close(playSound: false);
            // The handwriting is made for one interface scale.
            ManualHand.Dispose();
            needsBookInHand = needsBook;
            Build();
            ShowSpread(current);
            if (frame == null) { return; }
        }

        if (GUI.KeyboardDispatcher.Subscriber == null)
        {
            if (PlayerInput.KeyHit(Keys.Right)) { Turn(+1); }
            if (PlayerInput.KeyHit(Keys.Left)) { Turn(-1); }
        }

        frame?.AddToGUIUpdateList();
    }

    private static bool HoldsManual(Character? character)
    {
        if (character == null || character.Removed || character.IsDead || character.IsIncapacitated) { return false; }
        return character.HeldItems.Any(static item => item.Prefab.Identifier == ItemIds.FieldManual);
    }

    private static int SpreadOfPage(int pageIndex) => 1 + pageIndex / 2;

    private static void Turn(int direction)
    {
        int target = Math.Clamp(spread + direction, 0, SpreadCount - 1);
        if (target == spread) { return; }
        ShowSpread(target);
        SoundPlayer.PlayUISound(GUISoundType.Select);
    }

    // ---------------------------------------------------------------------------------------------------
    // The book
    // ---------------------------------------------------------------------------------------------------

    private static void Build()
    {
        builtForResolution = new Point(GameMain.GraphicsWidth, GameMain.GraphicsHeight);

        int tabHeight = GUI.IntScale(30);
        int width = Math.Min(GUI.IntScale(1060), (int)(GameMain.GraphicsWidth * 0.94f));
        int height = Math.Min(GUI.IntScale(650), (int)(GameMain.GraphicsHeight * 0.88f) - tabHeight);
        int coverEdge = GUI.IntScale(12);

        frame = new GUIFrame(new RectTransform(new Point(width, height + tabHeight), GUI.Canvas, Anchor.Center), style: null)
        {
            CanBeFocused = false,
        };

        // Children are placed in pixels from the top left corner of the frame.
        bookArea = new Rectangle(0, tabHeight, width, height);
        int pageWidth = (width - 2 * coverEdge) / 2;
        int pageHeight = height - 2 * coverEdge;
        leftPageArea = new Rectangle(coverEdge, tabHeight + coverEdge, pageWidth, pageHeight);
        rightPageArea = new Rectangle(coverEdge + pageWidth, tabHeight + coverEdge, pageWidth, pageHeight);

        new GUICustomComponent(new RectTransform(Vector2.One, frame.RectTransform), (sb, component) => DrawBook(sb, component.Rect.Location), null)
        {
            CanBeFocused = false,
        };

        // Swallows clicks on the book, so that they do not reach the world behind it.
        new GUIFrame(Place(frame, bookArea), style: null) { CanBeFocused = true, Color = Color.Transparent, HoverColor = Color.Transparent };

        int marginX = GUI.IntScale(36);
        int marginTop = GUI.IntScale(22);
        int marginBottom = GUI.IntScale(14);
        leftHolder = new GUIFrame(Place(frame, Shrink(leftPageArea, marginX, marginTop, marginBottom)), style: null) { CanBeFocused = false };
        rightHolder = new GUIFrame(Place(frame, Shrink(rightPageArea, marginX, marginTop, marginBottom)), style: null) { CanBeFocused = false };

        // Tabs on the top edge of the cover: contents and close.
        int closeWidth = GUI.IntScale(38);
        string contentsLabel = Texts.Get("manual_ui_contents");
        int contentsWidth = (int)GUIStyle.SmallFont.MeasureString(contentsLabel).X + GUI.IntScale(28);
        int tabGap = GUI.IntScale(6);
        var closeArea = new Rectangle(width - GUI.IntScale(24) - closeWidth, GUI.IntScale(2), closeWidth, tabHeight - GUI.IntScale(2));
        var contentsArea = new Rectangle(closeArea.X - tabGap - contentsWidth, closeArea.Y, contentsWidth, closeArea.Height);

        CreateDrawnButton(frame, contentsArea, Texts.Get("manual_ui_contents"),
            (sb, rect, hover) => DrawTab(sb, rect, hover, contentsLabel, cross: false),
            () => { if (spread != 0) { ShowSpread(0); } });
        CreateDrawnButton(frame, closeArea, Texts.Get("manual_ui_close"),
            (sb, rect, hover) => DrawTab(sb, rect, hover, null, cross: true),
            Close);

        // Page turners in the outer bottom corners of the pages.
        var turnerSize = new Point(GUI.IntScale(56), GUI.IntScale(30));
        int turnerInset = GUI.IntScale(14);
        var previousArea = new Rectangle(leftPageArea.X + turnerInset, leftPageArea.Bottom - turnerInset - turnerSize.Y, turnerSize.X, turnerSize.Y);
        var nextArea = new Rectangle(rightPageArea.Right - turnerInset - turnerSize.X, previousArea.Y, turnerSize.X, turnerSize.Y);
        previousButton = CreateDrawnButton(frame, previousArea, Texts.Get("manual_ui_previous"),
            (sb, rect, hover) => DrawTurner(sb, rect, hover, pointsRight: false), () => Turn(-1));
        nextButton = CreateDrawnButton(frame, nextArea, Texts.Get("manual_ui_next"),
            (sb, rect, hover) => DrawTurner(sb, rect, hover, pointsRight: true), () => Turn(+1));
    }

    private static void ShowSpread(int index)
    {
        if (frame == null || leftHolder == null || rightHolder == null) { return; }

        spread = Math.Clamp(index, 0, SpreadCount - 1);
        leftHolder.ClearChildren();
        rightHolder.ClearChildren();

        if (spread == 0)
        {
            BuildTitlePage(leftHolder);
            BuildContentsPage(rightHolder);
        }
        else
        {
            int first = (spread - 1) * 2;
            BuildPage(leftHolder, first, isLeft: true);
            if (first + 1 < ManualPages.Pages.Length)
            {
                BuildPage(rightHolder, first + 1, isLeft: false);
            }
        }

        if (previousButton != null) { previousButton.Visible = spread > 0; }
        if (nextButton != null) { nextButton.Visible = spread < SpreadCount - 1; }
    }

    // ---------------------------------------------------------------------------------------------------
    // Pages
    // ---------------------------------------------------------------------------------------------------

    private static void BuildTitlePage(GUIFrame holder)
    {
        int width = holder.Rect.Width;
        int height = holder.Rect.Height;
        int y = GUI.IntScale(34);

        if (ItemPrefab.Prefabs.TryGet(ItemIds.FieldManual, out ItemPrefab? prefab) && (prefab.InventoryIcon ?? prefab.Sprite) is Sprite emblem)
        {
            int emblemSize = GUI.IntScale(104);
            new GUIImage(Place(holder, new Rectangle((width - emblemSize) / 2, y, emblemSize, emblemSize)), emblem, scaleToFit: true)
            {
                CanBeFocused = false,
            };
            y += emblemSize + GUI.IntScale(16);
        }

        Written title = AddText(holder, Texts.Get("manual_cover_title"), ManualHand.Pen.Title, Ink, y, ManualHand.Align.Center);
        y += title.Height + GUI.IntScale(2);

        // Underlined twice, the second time in a hurry.
        int ruleWidth = (int)Math.Min(width, title.Block.Width + GUI.IntScale(30));
        AddStroke(holder, new Point((width - ruleWidth) / 2, y), new Point((width + ruleWidth) / 2, y - GUI.IntScale(3)), Lead, seed: 11, thickness: 3);
        AddStroke(holder, new Point((width - ruleWidth) / 2 + GUI.IntScale(14), y + GUI.IntScale(7)), new Point((width + ruleWidth) / 2 - GUI.IntScale(30), y + GUI.IntScale(5)), Lead, seed: 12);
        y += GUI.IntScale(20);

        Written subtitle = AddText(holder, Texts.Get("manual_cover_subtitle"), ManualHand.Pen.Strong, Pencil, y, ManualHand.Align.Center);
        y += subtitle.Height + GUI.IntScale(22);

        AddText(holder, ManualText.Get("manual_cover_blurb"), ManualHand.Pen.Body, Ink, y, ManualHand.Align.Center, inset: GUI.IntScale(20));

        Written hint = AddText(holder, Texts.Get("manual_cover_hint"), ManualHand.Pen.Small, Pencil, 0, ManualHand.Align.Center, inset: GUI.IntScale(50));
        hint.MoveTo(height - hint.Height - GUI.IntScale(4));
    }

    private static void BuildContentsPage(GUIFrame holder)
    {
        int width = holder.Rect.Width;
        int y = GUI.IntScale(2);

        Written heading = AddText(holder, Texts.Get("manual_ui_contents"), ManualHand.Pen.Heading, Ink, y, ManualHand.Align.Left);
        y += heading.Height;
        AddStroke(holder, new Point(0, y), new Point((int)heading.Block.Width + GUI.IntScale(24), y - GUI.IntScale(2)), Lead, seed: 21, thickness: 3);
        y += GUI.IntScale(14);

        int available = holder.Rect.Height - y - GUI.IntScale(40);
        int rowHeight = Math.Clamp(available / ManualPages.Chapters.Length, GUI.IntScale(24), GUI.IntScale(44));

        for (int i = 0; i < ManualPages.Chapters.Length; i++)
        {
            string chapter = ManualPages.Chapters[i];
            int firstPage = ManualPages.FirstPageOf(chapter);
            if (firstPage < 0) { continue; }

            string number = (i + 1) + ".";
            string chapterTitle = Texts.Get(ManualPages.ChapterKey(chapter));
            string pageNumber = (firstPage + 1).ToString();
            int seed = 300 + i * 13;
            CreateDrawnButton(holder, new Rectangle(0, y, width, rowHeight), string.Empty,
                (sb, rect, hover) => DrawContentsRow(sb, rect, hover, number, chapterTitle, pageNumber, seed),
                () => ShowSpread(SpreadOfPage(firstPage)));
            y += rowHeight;
        }
    }

    private static void BuildPage(GUIFrame holder, int pageIndex, bool isLeft)
    {
        ManualPage page = ManualPages.Pages[pageIndex];
        int width = holder.Rect.Width;
        int height = holder.Rect.Height;
        int gap = GUI.IntScale(10);
        int seed = 1000 + pageIndex * 97;

        // Running head: the chapter on the outer side, in pencil, with a line under it.
        string chapter = Texts.Get(ManualPages.ChapterKey(page.Chapter));
        Written head = AddText(holder, chapter, ManualHand.Pen.Small, Pencil, -GUI.IntScale(4), isLeft ? ManualHand.Align.Left : ManualHand.Align.Right);
        int y = head.Height - GUI.IntScale(4);
        AddStroke(holder, new Point(0, y), new Point(width, y + (int)(ManualHand.Wobble(seed, 1) * GUI.IntScale(3))), Lead, seed, twice: false);
        y += GUI.IntScale(8);

        // Foot: the page number in the middle. The page turners sit in the outer corners.
        int footHeight = GUI.IntScale(30);
        Written foot = AddText(holder, "- " + (pageIndex + 1) + " -", ManualHand.Pen.Small, Pencil, 0, ManualHand.Align.Center);
        foot.MoveTo(height - footHeight + (footHeight - foot.Height) / 2);
        int bottom = height - footHeight - GUI.IntScale(4);

        // Title, underlined, with the icon of the fault beside it.
        int iconSize = 0;
        if (page.Icon != null && Enum.TryParse(page.Icon, out SymptomIcons.Kind iconKind) && SymptomIcons.Get(iconKind) is Sprite icon)
        {
            iconSize = GUI.IntScale(44);
            new GUIImage(Place(holder, new Rectangle(width - iconSize, y, iconSize, iconSize)), icon, scaleToFit: true)
            {
                CanBeFocused = false,
            };
        }
        Written title = AddText(holder, Texts.Get(page.TitleKey), ManualHand.Pen.Heading, Ink, y, ManualHand.Align.Left,
            rightInset: iconSize > 0 ? iconSize + gap : 0);
        int underline = y + title.Height - GUI.IntScale(3);
        AddStroke(holder, new Point(0, underline), new Point((int)title.Block.Width + GUI.IntScale(16), underline - GUI.IntScale(2)), Lead, seed + 2, thickness: 3);
        y += Math.Max(title.Height, iconSize) + gap;

        if (page.HasChain)
        {
            string[] steps = ManualText.GetPlain(page.ChainKey).Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var chips = new List<(Rectangle Area, string Label)>();
            int chainHeight = LayoutChain(steps, width, chips);
            int chainSeed = seed + 40;
            new GUICustomComponent(Place(holder, new Rectangle(0, y, width, chainHeight)), (sb, component) => DrawChain(sb, component.Rect.Location, chips, chainSeed), null)
            {
                CanBeFocused = false,
            };
            y += chainHeight + gap + GUI.IntScale(4);
        }

        if (page.HasNeeds)
        {
            y += AddNeeds(holder, ManualText.Get(page.NeedsKey), y, width, seed + 60) + gap;
        }

        // The note stands at the foot of the page, whatever the length of the text above it.
        if (page.Note != ManualNoteKind.None)
        {
            GUIComponent note = AddNote(holder, ManualText.Get(page.NoteKey), page.Note, width, seed + 80);
            bottom -= note.Rect.Height;
            note.RectTransform.AbsoluteOffset = new Point(0, bottom);
            bottom -= gap;
        }

        // The body takes what is left. A text that is too long for it (a translation, a large interface
        // scale) is written smaller until it fits.
        Written body = AddText(holder, ManualText.Get(page.BodyKey), ManualHand.Pen.Body, Ink, y, ManualHand.Align.Left);
        for (float scale = 0.95f; scale >= 0.7f && body.Height > bottom - y; scale -= 0.05f)
        {
            body.Rewrite(scale);
        }
    }

    /// <summary>What a repair takes: a label pressed hard and underlined, and the list beside it.</summary>
    private static int AddNeeds(GUIFrame holder, string text, int y, int width, int seed)
    {
        string label = Texts.Get("manual_ui_needs") + ":";
        int labelWidth = (int)ManualHand.Measure(label, ManualHand.Pen.Strong) + GUI.IntScale(10);

        Written labelText = AddText(holder, label, ManualHand.Pen.Strong, ToolBlue, y, ManualHand.Align.Left);
        int line = y + labelText.Height - GUI.IntScale(4);
        AddStroke(holder, new Point(0, line), new Point(labelWidth - GUI.IntScale(10), line - GUI.IntScale(1)), ToolBlue, seed, twice: false);

        Written list = AddText(holder, text, ManualHand.Pen.Body, Ink, y, ManualHand.Align.Left, inset: labelWidth, rightInset: -labelWidth);
        return Math.Max(labelText.Height, list.Height);
    }

    /// <summary>A note: boxed in by hand in another pen, with a mark in front that says how much it matters.</summary>
    private static GUIComponent AddNote(GUIFrame holder, string text, ManualNoteKind kind, int width, int seed)
    {
        bool warning = kind == ManualNoteKind.Warning;
        Color accent = warning ? WarningRed : TipAmber;
        string mark = warning ? "!" : "*";
        int padding = GUI.IntScale(8);
        int markWidth = GUI.IntScale(26);
        int textX = padding + markWidth;

        ManualHand.Block block = ManualHand.Layout(text, ManualHand.Pen.Body, 0.95f, width - textX - padding, Ink);
        ManualHand.Block markBlock = ManualHand.Layout(mark, ManualHand.Pen.Heading, 1f, markWidth, accent, ManualHand.Align.Center);
        int boxHeight = Math.Max(block.Height, markBlock.Height - GUI.IntScale(8)) + 2 * padding;

        return new GUICustomComponent(Place(holder, new Rectangle(0, 0, width, boxHeight)), (sb, component) =>
        {
            Rectangle area = component.Rect;
            // A warning has been gone over with a highlighter as well.
            if (warning) { ManualHand.Highlight(sb, new Rectangle(area.X + padding, area.Y + padding / 2, area.Width - 2 * padding, area.Height - padding), accent * 0.10f, seed); }
            ManualHand.Box(sb, area, accent, seed, warning ? 3f : 2.5f);
            ManualHand.Draw(sb, markBlock, new Vector2(area.X + padding / 2, area.Y + padding - GUI.IntScale(8)));
            ManualHand.Draw(sb, block, new Vector2(area.X + textX, area.Y + padding));
        }, null)
        {
            CanBeFocused = false,
        };
    }

    /// <summary>A text written across the page at height <paramref name="y"/>, as tall as its lines.</summary>
    private sealed class Written
    {
        private readonly string text;
        private readonly ManualHand.Pen pen;
        private readonly Color color;
        private readonly ManualHand.Align align;
        private readonly GUICustomComponent component;

        public ManualHand.Block Block { get; private set; }
        public int Height => Block.Height;

        public Written(GUIFrame holder, Rectangle area, string text, ManualHand.Pen pen, Color color, ManualHand.Align align)
        {
            this.text = text;
            this.pen = pen;
            this.color = color;
            this.align = align;
            Block = ManualHand.Layout(text, pen, 1f, area.Width, color, align);
            component = new GUICustomComponent(Place(holder, new Rectangle(area.X, area.Y, area.Width, Block.Height)),
                (sb, c) => ManualHand.Draw(sb, Block, c.Rect.Location.ToVector2()), null)
            {
                CanBeFocused = false,
            };
        }

        /// <summary>Writes the same text again at another size.</summary>
        public void Rewrite(float scale)
        {
            Block = ManualHand.Layout(text, pen, scale, component.Rect.Width, color, align);
            component.RectTransform.Resize(new Point(component.Rect.Width, Block.Height));
        }

        public void MoveTo(int y)
        {
            component.RectTransform.AbsoluteOffset = new Point(component.RectTransform.AbsoluteOffset.X, y);
        }
    }

    private static Written AddText(GUIFrame holder, string text, ManualHand.Pen pen, Color color, int y, ManualHand.Align align, int inset = 0, int rightInset = 0)
    {
        return new Written(holder, new Rectangle(inset, y, holder.Rect.Width - 2 * inset - rightInset, 0), text, pen, color, align);
    }

    /// <summary>A line drawn by hand, in pixels from the top left corner of the page.</summary>
    private static void AddStroke(GUIFrame holder, Point from, Point to, Color color, int seed, int thickness = 2, bool twice = true)
    {
        new GUICustomComponent(Place(holder, new Rectangle(0, 0, holder.Rect.Width, holder.Rect.Height)), (sb, component) =>
        {
            Vector2 origin = component.Rect.Location.ToVector2();
            ManualHand.Stroke(sb, origin + from.ToVector2(), origin + to.ToVector2(), color, seed, thickness, twice);
        }, null)
        {
            CanBeFocused = false,
        };
    }

    // ---------------------------------------------------------------------------------------------------
    // Diagrams: a row of boxed steps with arrows between them
    // ---------------------------------------------------------------------------------------------------

    private static int ChipHeight => GUI.IntScale(28);
    private static int ArrowWidth => GUI.IntScale(36);

    /// <summary>Places the steps in rows that fit the width and returns the height of all rows.</summary>
    private static int LayoutChain(string[] steps, int width, List<(Rectangle Area, string Label)> chips)
    {
        int padding = GUI.IntScale(9);
        int rowGap = GUI.IntScale(14);
        int x = 0;
        int y = 0;

        for (int i = 0; i < steps.Length; i++)
        {
            int chipWidth = (int)ManualHand.Measure(steps[i], ManualHand.Pen.Small) + 2 * padding;
            // Every step but the first has its arrow in front of it, also at the start of a new row.
            int lead = i == 0 ? 0 : ArrowWidth;
            if (x > 0 && x + lead + chipWidth > width)
            {
                x = 0;
                y += ChipHeight + rowGap;
            }
            chips.Add((new Rectangle(x + lead, y, chipWidth, ChipHeight), steps[i]));
            x += lead + chipWidth;
        }

        return y + ChipHeight;
    }

    private static void DrawChain(SpriteBatch sb, Point origin, List<(Rectangle Area, string Label)> chips, int seed)
    {
        for (int i = 0; i < chips.Count; i++)
        {
            Rectangle area = chips[i].Area;
            area.Offset(origin);
            // No two boxes sit on quite the same line.
            area.Y += (int)(ManualHand.Wobble(seed + i, 5) * GUI.IntScale(2));
            bool last = i == chips.Count - 1;

            if (i > 0)
            {
                float midY = area.Center.Y + ManualHand.Wobble(seed + i, 6) * GUI.IntScale(2);
                ManualHand.Arrow(sb, new Vector2(area.X - ArrowWidth + GUI.IntScale(9), midY), new Vector2(area.X - GUI.IntScale(10), area.Center.Y),
                    Lead, seed + i * 17, GUI.IntScale(5));
            }

            // The last step is where the chain ends up: boxed in red, and gone over with a highlighter.
            if (last) { ManualHand.Highlight(sb, new Rectangle(area.X + GUI.IntScale(6), area.Y + GUI.IntScale(5), area.Width - GUI.IntScale(12), area.Height - GUI.IntScale(10)), WarningRed * 0.13f, seed + i); }
            ManualHand.Box(sb, area, last ? WarningRed : Lead, seed + i * 31, last ? 3f : 2f);

            ManualHand.Block label = ManualHand.Layout(chips[i].Label, ManualHand.Pen.Small, 1f, area.Width, last ? WarningRed : Ink, ManualHand.Align.Center);
            ManualHand.Draw(sb, label, new Vector2(area.X, area.Y + (area.Height - label.Height) / 2f));
        }
    }

    // ---------------------------------------------------------------------------------------------------
    // Drawing
    // ---------------------------------------------------------------------------------------------------

    private static void DrawBook(SpriteBatch sb, Point origin)
    {
        Rectangle book = bookArea;
        book.Offset(origin);
        Rectangle left = leftPageArea;
        left.Offset(origin);
        Rectangle right = rightPageArea;
        right.Offset(origin);

        // Shadow under the book, then the cover.
        int shadow = GUI.IntScale(8);
        GUI.DrawRectangle(sb, new Rectangle(book.X + shadow, book.Y + shadow, book.Width, book.Height), Color.Black * 0.35f, isFilled: true);
        GUI.DrawRectangle(sb, book, Cover, isFilled: true);
        GUI.DrawRectangle(sb, book, CoverDark, isFilled: false, thickness: 2);
        GUI.DrawRectangle(sb, new Rectangle(book.X + 3, book.Y + 3, book.Width - 6, book.Height - 6), CoverLight * 0.5f, isFilled: false);

        // Rubbed corners and a scuffed lower edge, where the card shows through the cover.
        int scuff = GUI.IntScale(10);
        foreach (Point corner in new[] { book.Location, new Point(book.Right - scuff, book.Y), new Point(book.X, book.Bottom - scuff), new Point(book.Right - scuff, book.Bottom - scuff) })
        {
            GUI.DrawRectangle(sb, new Rectangle(corner.X, corner.Y, scuff, scuff), CoverScuff * 0.55f, isFilled: true);
        }
        GUI.DrawRectangle(sb, new Rectangle(book.X + book.Width / 5, book.Bottom - 3, book.Width / 4, 3), CoverScuff * 0.4f, isFilled: true);
        GUI.DrawRectangle(sb, new Rectangle(book.X + book.Width * 2 / 3, book.Bottom - 3, book.Width / 9, 3), CoverScuff * 0.3f, isFilled: true);

        // The edges of the pages underneath show at the bottom and at the outer sides: a ragged stack.
        int stack = Math.Max(2, GUI.IntScale(3));
        GUI.DrawRectangle(sb, new Rectangle(left.X - stack, left.Y + 2 * stack, left.Width + right.Width + 2 * stack, left.Height - stack), PageEdge * 0.8f, isFilled: true);
        GUI.DrawRectangle(sb, new Rectangle(left.X - stack / 2, left.Y + stack, left.Width + right.Width + stack + stack / 2, left.Height), PageEdge, isFilled: true);
        GUI.DrawRectangle(sb, new Rectangle(left.X, left.Y, left.Width + right.Width, left.Height), PaperFallback * 0.9f, isFilled: true);

        DrawPaper(sb, left, rightPage: false);
        DrawPaper(sb, right, rightPage: true);

        // The fold between the pages.
        GUI.DrawRectangle(sb, new Rectangle(right.X - 1, right.Y, 2, right.Height), Color.Black * 0.22f, isFilled: true);
    }

    /// <summary>
    /// The texture holds two worn pages side by side, the left one and the right one: stains, a fold and a
    /// dog-ear are not the same on both.
    /// </summary>
    private static void DrawPaper(SpriteBatch sb, Rectangle area, bool rightPage)
    {
        if (!paperLoadAttempted)
        {
            paperLoadAttempted = true;
            string? packageDir = Services.ContentPackage.ContentPackage?.Dir;
            string path = string.IsNullOrEmpty(packageDir) ? string.Empty : Path.Combine(packageDir, "Content", "UI", "FieldManualPaper.png");
            if (File.Exists(path))
            {
                paperLeft = new Sprite(path, new Rectangle(0, 0, PaperWidth, PaperHeight), Vector2.Zero, 0f);
                paperRight = new Sprite(path, new Rectangle(PaperWidth, 0, PaperWidth, PaperHeight), Vector2.Zero, 0f);
            }
        }

        Sprite? paper = rightPage ? paperRight : paperLeft;
        if (paper == null)
        {
            GUI.DrawRectangle(sb, area, PaperFallback, isFilled: true);
            return;
        }

        var scale = new Vector2(area.Width / (float)PaperWidth, area.Height / (float)PaperHeight);
        paper.Draw(sb, area.Location.ToVector2(), Color.White, Vector2.Zero, 0f, scale);
    }

    private static void DrawTab(SpriteBatch sb, Rectangle area, bool hover, string? label, bool cross)
    {
        // A tab is part of the cover and reaches down to its top edge.
        GUI.DrawRectangle(sb, area, hover ? CoverLight : Cover, isFilled: true);
        GUI.DrawRectangle(sb, area, CoverDark, isFilled: false, thickness: 2);

        if (cross)
        {
            float arm = GUI.IntScale(6);
            Vector2 center = area.Center.ToVector2();
            GUI.DrawLine(sb, center + new Vector2(-arm, -arm), center + new Vector2(arm, arm), Color.White, width: 2);
            GUI.DrawLine(sb, center + new Vector2(-arm, arm), center + new Vector2(arm, -arm), Color.White, width: 2);
        }
        else if (label != null)
        {
            Vector2 size = GUIStyle.SmallFont.MeasureString(label);
            GUI.DrawString(sb, new Vector2(area.Center.X - size.X / 2, area.Center.Y - size.Y / 2), label, Color.White, font: GUIStyle.SmallFont);
        }
    }

    /// <summary>An arrow drawn in the corner of the page; pressed harder under the mouse.</summary>
    private static void DrawTurner(SpriteBatch sb, Rectangle area, bool hover, bool pointsRight)
    {
        float dir = pointsRight ? 1f : -1f;
        Vector2 center = area.Center.ToVector2();
        float reach = area.Width * 0.36f;
        Color color = hover ? Ink : Pencil;
        ManualHand.Arrow(sb, center - new Vector2(reach * dir, GUI.IntScale(2)), center + new Vector2(reach * dir, 0f), color,
            pointsRight ? 71 : 72, GUI.IntScale(8), hover ? 3f : 2f);
    }

    private static void DrawContentsRow(SpriteBatch sb, Rectangle area, bool hover, string number, string title, string pageNumber, int seed)
    {
        int inset = GUI.IntScale(6);
        int numberColumn = GUI.IntScale(34);
        ManualHand.Block titleBlock = ManualHand.Layout(title, ManualHand.Pen.Strong, 1f, area.Width, hover ? ToolBlue : Ink);
        ManualHand.Block numberBlock = ManualHand.Layout(number, ManualHand.Pen.Strong, 1f, numberColumn, Pencil);
        ManualHand.Block pageBlock = ManualHand.Layout(pageNumber, ManualHand.Pen.Strong, 1f, area.Width, hover ? ToolBlue : Ink);
        float textY = area.Center.Y - titleBlock.Height / 2f;
        float titleX = area.X + inset + numberColumn;
        float pageX = area.Right - inset - pageBlock.Width;

        if (hover)
        {
            ManualHand.Highlight(sb, new Rectangle((int)titleX - 4, (int)textY + titleBlock.Height / 5, (int)titleBlock.Width + 8, titleBlock.Height * 3 / 5), TipAmber * 0.28f, seed);
        }

        ManualHand.Draw(sb, numberBlock, new Vector2(area.X + inset, textY));
        ManualHand.Draw(sb, titleBlock, new Vector2(titleX, textY));
        ManualHand.Draw(sb, pageBlock, new Vector2(pageX, textY));

        // A row of dots from the title to the page number, put down one by one.
        float from = titleX + titleBlock.Width + GUI.IntScale(10);
        float to = pageX - GUI.IntScale(8);
        int step = Math.Max(5, GUI.IntScale(9));
        float dotY = textY + titleBlock.Height * 0.66f;
        int dot = Math.Max(2, GUI.IntScale(2));
        int n = 0;
        for (float x = from; x < to; x += step, n++)
        {
            GUI.DrawRectangle(sb, new Rectangle((int)(x + ManualHand.Wobble(seed, n) * 1.5f), (int)(dotY + ManualHand.Wobble(seed, n + 500) * 1.5f), dot, dot), Pencil * 0.8f, isFilled: true);
        }
    }

    // ---------------------------------------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------------------------------------

    /// <summary>A button without a style of its own: what it looks like is drawn by <paramref name="draw"/>.</summary>
    private static GUIButton CreateDrawnButton(GUIFrame parent, Rectangle area, string toolTip, Action<SpriteBatch, Rectangle, bool> draw, Action onClicked)
    {
        var button = new GUIButton(Place(parent, area), style: null)
        {
            Color = Color.Transparent,
            HoverColor = Color.Transparent,
            PressedColor = Color.Transparent,
            SelectedColor = Color.Transparent,
            ToolTip = toolTip,
            OnClicked = (_, _) =>
            {
                onClicked();
                return true;
            },
        };

        new GUICustomComponent(new RectTransform(Vector2.One, button.RectTransform),
            (sb, component) => draw(sb, component.Rect, button.State is GUIComponent.ComponentState.Hover or GUIComponent.ComponentState.Pressed or GUIComponent.ComponentState.HoverSelected), null)
        {
            CanBeFocused = false,
        };
        return button;
    }

    /// <summary>A place inside <paramref name="parent"/>, in pixels from its top left corner.</summary>
    private static RectTransform Place(GUIComponent parent, Rectangle area)
    {
        return new RectTransform(area.Size, parent.RectTransform, Anchor.TopLeft) { AbsoluteOffset = area.Location };
    }

    private static Rectangle Shrink(Rectangle area, int sides, int top, int bottom)
    {
        return new Rectangle(area.X + sides, area.Y + top, area.Width - 2 * sides, area.Height - top - bottom);
    }
}
