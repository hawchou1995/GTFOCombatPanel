using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace HawChow.GTFOCombatPanel;

// What the renderer needs: one entry per row and column, holding that cell's fields, plus the
// colour of the cell. Field-level content is what lets a merged column right align every value
// in its own slot instead of pushing the whole group around.
internal sealed class TableContent
{
    internal PanelColumn[] Columns;
    internal string[][][] Text;
    internal Color[,] Colors;
    // How the cells of a multi-value group are printed: when set, the values of one cell are drawn
    // as one right-aligned string held apart by this separator instead of as separate slots.
    internal string FieldSeparator;
    // Rows that carry a hairline above them, so the board reads in sections instead of as one block.
    internal bool[] Dividers;
    internal ImpactRowKind[] Kinds;

    internal int Rows => Text != null ? Text.Length : 0;
    internal int ColumnCount => Columns != null ? Columns.Length : 0;
    // 1.19.62: the settlement board's one squad-level line - the round's created-enemy figure - as the header band
    // draws it. It is carried beside the cells, never inside them: the table has the same rows and columns, and the
    // renderer measures nothing for it here, because the band measures that line with its own font and its own slot.
    internal string Figure;
    internal string[] Cell(int row, int column)
    {
        if (Text == null || row < 0 || row >= Text.Length) return Array.Empty<string>();
        var rowCells = Text[row];
        if (rowCells == null || column < 0 || column >= rowCells.Length) return Array.Empty<string>();
        return rowCells[column] ?? Array.Empty<string>();
    }
}

// Screen-space table rendering.
//
// The table is drawn with IMGUI, in window pixels. IMGUI is composited after every camera and
// every canvas, so the table inherits no view and no HUD motion at all: its position changes only
// when the configuration does.
internal static class HudTable
{
    private static GUIStyle _style;
    private static int _styleFontSize = -1;
    private static Font _font;
    private static Texture2D _backdrop;
    private static bool _loggedFont;

    internal static GUIStyle Style(int fontSize)
    {
        if (fontSize < 1) fontSize = 1;
        if (_style != null && _styleFontSize == fontSize) return _style;
        _styleFontSize = fontSize;
        var style = new GUIStyle(GUI.skin.label);
        style.richText = false;
        style.wordWrap = false;
        style.clipping = TextClipping.Clip;
        style.alignment = TextAnchor.UpperRight;
        style.fontSize = fontSize;
        style.padding = new RectOffset(0, 4, 0, 0);
        Font font = FontFor(fontSize);
        if (font != null) style.font = font;
        _style = style;
        return _style;
    }

    // How tall one row has to be for this face, measured rather than assumed.
    //
    // The face is a single cached object (`FontFor` hands the same one back for every size), so its
    // `lineHeight` is fixed and dividing it by whatever size was asked for produced a ratio that moved
    // with the caller - which is why the board appeared to rescale itself on an F8 redraw. `font.fontSize`
    // is the size that line height actually belongs to, so the ratio is the face constant it was always
    // meant to be, and it is measured once rather than per size.
    internal static float RowEm(int fontSize)
    {
        if (_rowEm > 1f) return _rowEm;
        try
        {
            Font font = FontFor(fontSize < 1 ? 1 : fontSize);
            if (font != null)
            {
                int faceSize = font.fontSize;
                float ratio = faceSize > 0 ? font.lineHeight / (float)faceSize : 0f;
                // Guard against a face that reports nothing or something wild; the bound is only a bound.
                if (ratio >= 1.02f && ratio <= 2.5f) _rowEm = ratio;
            }
        }
        catch { }
        return _rowEm;
    }
    private static float _rowEm = PanelGeometry.MinimumRowEm;
    // The in-level HUD and result board share this renderer, so both borrow the active GTFO TMP face.
    // A TMP atlas itself cannot be assigned to GUIStyle; use its source Font, then the TMP face family.
    internal static Font FontFor(int fontSize)
    {
        if (_font != null && _font.Pointer != IntPtr.Zero) return _font;
        string nativeError = null;
        try
        {
            TMP_FontAsset asset = FindNativeCjkFontAsset();
            if (asset != null)
            {
                Font source = asset.sourceFontFile;
                if (source != null && source.Pointer != IntPtr.Zero)
                {
                    _font = source;
                    LogFont($"'{_font.name}' reused from GTFO TMP asset '{asset.name}'");
                    return _font;
                }

                string family = asset.faceInfo.familyName;
                if (!string.IsNullOrWhiteSpace(family))
                {
                    _font = CreateDynamicFont(new[] { family }, fontSize);
                    if (IsUsableFont(_font))
                    {
                        LogFont($"'{_font.name}' created from GTFO TMP face '{family}' (asset '{asset.name}')");
                        return _font;
                    }
                }
                nativeError = "the selected GTFO TMP asset exposed neither a usable source font nor a system face";
            }
            else nativeError = "TMP_Settings has no loaded font asset with direct CJK glyphs";
        }
        catch (Exception error) { nativeError = error.GetType().Name + ": " + error.Message; }

        try
        {
            _font = CreateDynamicFont(new[]
            {
                "Microsoft YaHei UI", "Microsoft YaHei", "SimHei", "SimSun", "Noto Sans CJK SC", "Arial"
            }, fontSize);
            if (IsUsableFont(_font))
            {
                LogFont($"'{_font.name}' loaded from the operating system as a fallback; GTFO TMP font unavailable ({nativeError})");
                return _font;
            }
        }
        catch (Exception error) { nativeError = (nativeError ?? string.Empty) + "; OS fallback: " + error.Message; }

        if (!IsUsableFont(_font)) _font = null;
        if (!_loggedFont)
        {
            _loggedFont = true;
            Plugin.Logger?.LogWarning("[DIAG] no usable GTFO TMP or CJK system font was available; the table keeps GUI.skin.label: " + nativeError);
        }
        return _font;
    }

    private static TMP_FontAsset FindNativeCjkFontAsset()
    {
        var candidates = new List<TMP_FontAsset>();
        var seen = new HashSet<IntPtr>();
        TMP_FontAsset defaultAsset = TMP_Settings.defaultFontAsset;
        if (defaultAsset == null) defaultAsset = TMP_Settings.GetFontAsset();
        AddFontAsset(candidates, seen, defaultAsset);
        if (defaultAsset != null) AddFontAssets(candidates, seen, defaultAsset.fallbackFontAssetTable);
        AddFontAssets(candidates, seen, TMP_Settings.fallbackFontAssets);

        for (int index = 0; index < candidates.Count && index < 128; index++)
        {
            TMP_FontAsset candidate = candidates[index];
            if (candidate == null) continue;
            try
            {
                if (candidate.HasCharacter('任', false, false) && candidate.HasCharacter('务', false, false))
                    return candidate;
            }
            catch { }
            AddFontAssets(candidates, seen, candidate.fallbackFontAssetTable);
        }
        return null;
    }

    private static void AddFontAssets(List<TMP_FontAsset> target, HashSet<IntPtr> seen,
        Il2CppSystem.Collections.Generic.List<TMP_FontAsset> source)
    {
        if (source == null) return;
        foreach (TMP_FontAsset asset in source) AddFontAsset(target, seen, asset);
    }

    private static void AddFontAsset(List<TMP_FontAsset> target, HashSet<IntPtr> seen, TMP_FontAsset asset)
    {
        if (asset == null || asset.Pointer == IntPtr.Zero || target.Count >= 128 || !seen.Add(asset.Pointer)) return;
        target.Add(asset);
    }

    private static Font CreateDynamicFont(string[] familyNames, int fontSize)
    {
        var font = new Font();
        var names = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStringArray(familyNames);
        Font.Internal_CreateDynamicFont(font, names, Math.Max(8, fontSize));
        return font;
    }

    private static bool IsUsableFont(Font font) => font != null && font.Pointer != IntPtr.Zero;

    private static void LogFont(string message)
    {
        if (_loggedFont) return;
        _loggedFont = true;
        Plugin.Logger?.LogInfo("[DIAG] table font: " + message + "; shared by the in-level HUD and settlement board.");
    }

    // Width the font really needs for one line, in pixels. IMGUI measures the same atlas it will
    // draw with, so a measured slot is a slot that cannot truncate.
    internal static float Measure(string text, int fontSize, bool includeBold = false)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        GUIStyle style = Style(fontSize);
        if (style == null) return 0;
        try
        {
            FontStyle previous = style.fontStyle;
            try
            {
                style.fontStyle = FontStyle.Normal;
                var content = new GUIContent(text);
                float normal = style.CalcSize(content).x;
                style.fontStyle = FontStyle.Bold;
                float width = includeBold ? Mathf.Max(normal, style.CalcSize(content).x) : normal;
                return float.IsFinite(width) && width > 0 ? width : 0;
            }
            finally { style.fontStyle = previous; }
        }
        catch { return 0; }
    }

    // Column widths for a whole table.
    //
    // The in-level HUD keeps one slot per field, each as wide as the widest value that lands in it, and the
    // whole table is scaled down together if it would outgrow its box.
    //
    // The settlement board is measured differently, and deliberately so: its player columns are a table of
    // the same kind of figure, so they are all given one width - the widest of them - and the label column
    // is measured on its own. Equal player columns are what makes `#1`, `#2`, `#3` line up down the board
    // instead of each finding its own width, and it is the whole table, glyph size included, that is then
    // scaled as one to fit the screen.
    internal static PanelGrid BuildGrid(TableContent content, int fontSize, PanelDensity density, float maxWidth, float maxHeight,
        int minimumPixels = 6)
    {
        using var timing = ResultGuiTiming.Measure(ResultGuiPhase.Grid);
        if (content == null || content.ColumnCount == 0 || content.Rows == 0) return null;
        float separatorWidth = PanelGeometry.FieldGap(fontSize, density);
        var metrics = new PanelColumnMetrics[content.ColumnCount];
        if (content.FieldSeparator != null)
        {
            // One measured width per column, then the settlement board's own rule for turning them into the
            // widths it draws with: the row label keeps its own width and every value column is given the
            // widest of them, which is what lines `#1`..`#N` up down the board. Nothing here looks at the
            // page the board is drawn on, so a wider page leaves the board at the width its figures measured.
            var measured = new float[content.ColumnCount];
            // Unity IMGUI is synchronous here: all joined cells use this font size and the same cached Style.
            // Only successful identical text measurements are reused, and only until this BuildGrid returns.
            var widthPass = new SettlementWidthPass(fontSize, Measure);
            using var cellsTiming = ResultGuiTiming.Measure(ResultGuiPhase.GridCells);
            for (int column = 0; column < content.ColumnCount; column++)
            {
                float width = 0f;
                for (int row = 0; row < content.Rows; row++)
                {
                    string joined = string.Join(content.FieldSeparator, content.Cell(row, column));
                    width = Mathf.Max(width, widthPass.Width(joined));
                }
                measured[column] = width;
            }
            float[] widths = PanelGeometry.SettlementColumnWidths(content.Columns, measured, fontSize);
            for (int column = 0; column < content.ColumnCount; column++)
                metrics[column] = new PanelColumnMetrics(new[] { widths[column] });
        }
        else
        {
            for (int column = 0; column < content.ColumnCount; column++)
            {
                int maxFields = 1;
                for (int row = 0; row < content.Rows; row++) maxFields = Mathf.Max(maxFields, content.Cell(row, column).Length);
                float floor = PanelGeometry.MinimumWidth(content.Columns[column], fontSize) / maxFields;
                var widths = new float[maxFields];
                for (int field = 0; field < maxFields; field++) widths[field] = floor;
                for (int row = 0; row < content.Rows; row++)
                {
                    string[] fields = content.Cell(row, column);
                    for (int field = 0; field < fields.Length; field++)
                    {
                        int slot = maxFields - fields.Length + field;
                        if (slot < 0 || slot >= maxFields) continue;
                        float width = Mathf.Max(PanelGeometry.EstimateTextWidth(fields[field], fontSize), Measure(fields[field], fontSize));
                        widths[slot] = Mathf.Max(widths[slot], width);
                    }
                }
                metrics[column] = new PanelColumnMetrics(widths);
            }
        }
        // A column of figures is right-aligned so it shares one right edge down the board; a label or a
        // player's name reads from the left instead.
        bool[] rightAligned = null;
        if (content.Kinds != null)
        {
            rightAligned = new bool[content.ColumnCount];
            for (int column = 0; column < content.ColumnCount; column++)
                rightAligned[column] = content.Columns[column] != PanelColumn.ImpactLabel;
        }
        // One measurement for the whole build: the row asks for the face's own line height at the size
        // being tried, so fitting the table to a box shrinks the row with the glyph instead of pinning it.
        PanelGrid grid = PanelGeometry.Build(metrics, separatorWidth, fontSize, content.Rows, density, 1f, rightAligned, RowEm(fontSize));
        float fit = grid.FitFactor(maxWidth, maxHeight);
        if (fit < 0.999f)
        {
            if (content.FieldSeparator != null)
            {
                // The settlement board shrinks as one object: a smaller glyph, proportionally narrower
                // columns and a proportionally shorter row, which is what keeps the player columns equal
                // and the table's proportions the same at every resolution.
                // The smallest glyph size this build may shrink the settlement board to. The caller passes the
                // readability floor it derived from the lobby button's own measured height; the in-level HUD
                // passes nothing and keeps the historical six pixels, so its behaviour is untouched.
                // The floor the caller passes is honoured as given: a settlement band that cannot hold the readable
                // minimum hands over its own answer (`ResultsBandFit.FloorForBand`) and the glyph and the row shrink
                // together. The in-level HUD passes nothing and keeps the historical six pixels.
                int floor = minimumPixels < 1 ? 1 : minimumPixels;
                int working = Mathf.Max(floor, Mathf.FloorToInt(fontSize * Mathf.Clamp(fit, PanelGeometry.MinimumShrink, 1f)));
                int guard = 0;
                do
                {
                    grid = PanelGeometry.Build(metrics, separatorWidth, fontSize, content.Rows, density, working / (float)fontSize, rightAligned, RowEm(working));
                    if (Fits(grid, maxWidth, maxHeight)) break;
                    working--;
                }
                while (working > floor && guard++ < 400);
            }
            else grid = PanelGeometry.Build(metrics, separatorWidth, fontSize, content.Rows, density, fit, rightAligned, RowEm(fontSize));
        }
        // The fit factor is a ratio, and the rebuild rounds the glyph size, so a grid can come back a
        // fraction of a pixel taller than the box it was asked to fit - which is exactly how a board that
        // fitted in principle got refused by a `>` comparison at draw time. Shrink the HUD's glyph size
        // until the grid really fits, or until it is too small to be worth drawing.
        if (content.FieldSeparator == null && maxHeight > 0f && float.IsFinite(maxHeight))
        {
            int guard = 0;
            int working = fontSize;
            while (grid.Height > maxHeight && working > 6 && guard++ < 40)
            {
                working--;
                grid = PanelGeometry.Build(metrics, separatorWidth, working, content.Rows, density, 1f, rightAligned, RowEm(working));
            }
        }
        return grid;
    }

    private static bool Fits(PanelGrid grid, float maxWidth, float maxHeight)
    {
        if (grid == null) return false;
        if (maxWidth > 0f && float.IsFinite(maxWidth) && grid.Width > maxWidth + 0.01f) return false;
        if (maxHeight > 0f && float.IsFinite(maxHeight) && grid.Height > maxHeight + 0.01f) return false;
        return true;
    }

    internal static void Draw(PanelGrid grid, float originX, float originY, TableContent content, float opacity = 1f)
        => Draw(grid, originX, originY, content, opacity, 0, 0, 0f);

    // The settlement board's scrolled repaint.
    //
    // `firstRow` is the first *scrollable* row on screen and `visibleRows` the number of rows the plate really
    // holds; `plateHeight` is that many rows in pixels. The frozen rows (`ResultsScroll.FrozenRows`, the column
    // header that carries the four player names) are drawn from the table's own head on every frame, the rows
    // below them are drawn from `firstRow` downwards, and the whole plate is clipped to its own rectangle - so
    // nothing is drawn below the plate, nothing is drawn beside it, and the button under it is never reached
    // however tall the table is. A call with no window (`visibleRows == 0`, or a table that fits) is the
    // historical draw, byte for byte: the settlement board only takes this path when it really overflows.
    internal static void Draw(PanelGrid grid, float originX, float originY, TableContent content, float opacity,
        int firstRow, int visibleRows, float plateHeight)
    {
        using var timing = ResultGuiTiming.Measure(ResultGuiPhase.Table);
        if (grid == null || grid.Columns == 0 || content == null) return;
        int rows = Math.Min(grid.Rows, content.Rows);
        // A table that fits, or a caller that asked for no window, is the historical draw; only a board that
        // really overflows takes the clipped path below.
        if (visibleRows > 0 && (firstRow > ResultsScroll.FrozenRows || visibleRows < rows))
        {
            DrawWindow(grid, originX, originY, content, opacity, firstRow, visibleRows, plateHeight, rows);
            return;
        }
        GUIStyle style = Style(Mathf.Max(1, Mathf.RoundToInt(grid.FontPixels)));
        if (style == null) return;

        Texture2D backdrop = Backdrop();
        if (backdrop != null)
        {
            Color previous = GUI.color;
            // How heavy the in-level plate is, is the player's setting (`[Layout] PanelOpacity`); the
            // settlement board keeps its own approved value. Both are read here, on every draw, so an edit
            // to the file - or a hot reload - is on screen the next frame with no rebuild.
            float plate = PanelAppearance.Plate(Plugin.PanelOpacity != null ? Plugin.PanelOpacity.Value : float.NaN, content.Kinds != null);
            if (content.Kinds != null)
            {
                SettlementSurface(backdrop, grid, rows, content, originX, originY, plate * opacity);
            }
            else
            {
                // The in-level HUD is untouched: its own plate, its banding, its rules and its frame are the
                // shapes they have always had.
                GUI.color = new Color(0.04f, 0.05f, 0.06f, plate * opacity);
                GUI.DrawTexture(new Rect(originX, originY, grid.Width, grid.Height), backdrop);
                for (int row = 1; row < rows; row += 2)
                {
                    GUI.color = new Color(1f, 1f, 1f, ResultsAppearance.RowBandOpacity * opacity);
                    GUI.DrawTexture(new Rect(originX, originY + row * grid.RowHeight, grid.Width, grid.RowHeight), backdrop);
                }
                for (int row = 0; row < rows; row++)
                {
                    if (content.Dividers == null || row >= content.Dividers.Length || !content.Dividers[row]) continue;
                    GUI.color = new Color(1f, 1f, 1f, ResultsAppearance.RuleOpacity * opacity);
                    GUI.DrawTexture(new Rect(originX, originY + row * grid.RowHeight, grid.Width, 1f), backdrop);
                }
                GUI.color = new Color(1f, 1f, 1f, PanelAppearance.Frame(plate) * opacity);
                GUI.DrawTexture(new Rect(originX, originY, grid.Width, 1f), backdrop);
                GUI.DrawTexture(new Rect(originX, originY + grid.Height - 1f, grid.Width, 1f), backdrop);
                GUI.DrawTexture(new Rect(originX, originY, 1f, grid.Height), backdrop);
                GUI.DrawTexture(new Rect(originX + grid.Width - 1f, originY, 1f, grid.Height), backdrop);
            }
            GUI.color = previous;
        }

        for (int row = 0; row < rows; row++)
        {
            // Every value column follows the same right edge; only settlement row labels stay left-aligned.
            for (int column = 0; column < grid.Columns; column++)
            {
                string[] fields = content.Cell(row, column);
                Color color = content.Colors != null ? content.Colors[row, column] : Color.white;
                color.a *= opacity;
                style.normal.textColor = color;
                style.alignment = PanelAlignmentPolicy.IsRightAligned(content.Kinds != null, grid.IsRightAligned(column))
                    ? TextAnchor.UpperRight : TextAnchor.UpperLeft;
                style.fontStyle = content.Kinds != null && row < content.Kinds.Length &&
                    (content.Kinds[row] == ImpactRowKind.Score || content.Kinds[row] == ImpactRowKind.PlayerName || content.Kinds[row] == ImpactRowKind.Separator)
                    ? FontStyle.Bold : FontStyle.Normal;
                if (content.FieldSeparator != null)
                {
                    LayoutRect slot = grid.FieldRect(row, column, 0);
                    GUI.Label(new Rect(originX + slot.X, originY + slot.Y, slot.Width, slot.Height),
                        string.Join(content.FieldSeparator, fields), style);
                    continue;
                }
                for (int field = 0; field < fields.Length; field++)
                {
                    string text = fields[field];
                    if (string.IsNullOrEmpty(text)) continue;
                    LayoutRect slot = grid.FieldRectAligned(row, column, fields.Length, field);
                    GUI.Label(new Rect(originX + slot.X, originY + slot.Y, slot.Width, slot.Height), text, style);
                }
            }
        }
    }

    // The scrolled plate.
    //
    // One drawing pass, clipped to the plate's own rectangle: the frozen header row on slot 0, the scrollable
    // rows from `firstRow` in the slots under it. Every cell is still placed by the grid the table was measured
    // with (`FieldRect` / `FieldRectAligned`), so the columns do not move when the rows do, and `GUI.BeginClip`
    // is what makes "nothing outside the table" a fact of the drawing rather than a promise about the numbers.
    private static void DrawWindow(PanelGrid grid, float originX, float originY, TableContent content, float opacity,
        int firstRow, int visibleRows, float plateHeight, int rows)
    {
        float rowHeight = grid.RowHeight;
        if (!(rowHeight > 0f)) return;
        var view = new ScrollViewport(rows, ResultsScroll.FrozenRows, visibleRows, firstRow);
        float height = plateHeight > 0f ? Mathf.Min(plateHeight, view.Visible * rowHeight) : view.Visible * rowHeight;
        if (!(height > 0f) || !(grid.Width > 0f)) return;
        GUIStyle style = Style(Mathf.Max(1, Mathf.RoundToInt(grid.FontPixels)));
        if (style == null) return;
        Texture2D backdrop = Backdrop();
        GUI.BeginClip(new Rect(originX, originY, grid.Width, height));
        try
        {
            float left = 0f, top = 0f;
            if (backdrop != null)
            {
                Color previous = GUI.color;
                float plate = PanelAppearance.Plate(Plugin.PanelOpacity != null ? Plugin.PanelOpacity.Value : float.NaN, true);
                GUI.color = ToColor(ResultChromeTheme.Ground, plate * opacity);
                GUI.DrawTexture(new Rect(left, top, grid.Width, height), backdrop);
                Color rowBand = ToColor(ResultChromeTheme.GroundRaised, ResultChromeTheme.RowBandShare * plate * opacity);
                Color sectionBand = ToColor(ResultChromeTheme.GroundRaised, ResultChromeTheme.SectionBandShare * plate * opacity);
                for (int slot = 0; slot < view.Visible; slot++)
                {
                    int row = view.RowAt(slot);
                    if (row < 0) continue;
                    bool section = content.Dividers != null && row < content.Dividers.Length && content.Dividers[row];
                    if (!section && (row & 1) == 0) continue;
                    GUI.color = section ? sectionBand : rowBand;
                    GUI.DrawTexture(new Rect(left, top + slot * rowHeight, grid.Width, rowHeight), backdrop);
                }
                // The one accent on the surface stays the line the plate ends on, so a scrolled board still ends
                // the way an unscrolled one does.
                GUI.color = ToColor(ResultChromeTheme.Accent, 0.55f * plate * opacity);
                GUI.DrawTexture(new Rect(left, top + height - ResultChromeTheme.FocusRule, grid.Width, ResultChromeTheme.FocusRule), backdrop);
                GUI.color = previous;
            }
            for (int slot = 0; slot < view.Visible; slot++)
            {
                int row = view.RowAt(slot);
                if (row < 0) continue;
                float rowTop = slot * rowHeight;
                for (int column = 0; column < grid.Columns; column++)
                {
                    string[] fields = content.Cell(row, column);
                    Color color = content.Colors != null ? content.Colors[row, column] : Color.white;
                    color.a *= opacity;
                    style.normal.textColor = color;
                    style.alignment = PanelAlignmentPolicy.IsRightAligned(content.Kinds != null, grid.IsRightAligned(column))
                        ? TextAnchor.UpperRight : TextAnchor.UpperLeft;
                    style.fontStyle = content.Kinds != null && row < content.Kinds.Length &&
                        (content.Kinds[row] == ImpactRowKind.Score || content.Kinds[row] == ImpactRowKind.PlayerName || content.Kinds[row] == ImpactRowKind.Separator)
                        ? FontStyle.Bold : FontStyle.Normal;
                    if (content.FieldSeparator != null)
                    {
                        LayoutRect cell = grid.FieldRect(row, column, 0);
                        GUI.Label(new Rect(left + cell.X, top + rowTop, cell.Width, cell.Height),
                            string.Join(content.FieldSeparator, fields), style);
                        continue;
                    }
                    for (int field = 0; field < fields.Length; field++)
                    {
                        string text = fields[field];
                        if (string.IsNullOrEmpty(text)) continue;
                        LayoutRect cell = grid.FieldRectAligned(row, column, fields.Length, field);
                        GUI.Label(new Rect(left + cell.X, top + rowTop, cell.Width, cell.Height), text, style);
                    }
                }
            }
        }
        finally { GUI.EndClip(); }
    }

    // The settlement board's own surface, and the whole of the redesign: one graphite ground, ivory
    // figures, one accent. Hierarchy is a step of tone - a raised section band, a quieter row band - and
    // not a hairline, a border, a gradient or a shadow; the only rule on the surface is the accent line
    // the board ends on. The in-level HUD never reaches this method.
    private static void SettlementSurface(Texture2D backdrop, PanelGrid grid, int rows, TableContent content,
        float originX, float originY, float plate)
    {
        GUI.color = ToColor(ResultChromeTheme.Ground, plate);
        GUI.DrawTexture(new Rect(originX, originY, grid.Width, grid.Height), backdrop);
        Color rowBand = ToColor(ResultChromeTheme.GroundRaised, ResultChromeTheme.RowBandShare * plate);
        for (int row = 1; row < rows; row += 2)
        {
            GUI.color = rowBand;
            GUI.DrawTexture(new Rect(originX, originY + row * grid.RowHeight, grid.Width, grid.RowHeight), backdrop);
        }
        // A section is a raised band over its whole row, which is what makes the board read as sections of
        // one surface instead of as a block with lines through it.
        Color sectionBand = ToColor(ResultChromeTheme.GroundRaised, ResultChromeTheme.SectionBandShare * plate);
        for (int row = 0; content.Dividers != null && row < rows && row < content.Dividers.Length; row++)
        {
            if (!content.Dividers[row]) continue;
            GUI.color = sectionBand;
            GUI.DrawTexture(new Rect(originX, originY + row * grid.RowHeight, grid.Width, grid.RowHeight), backdrop);
        }
        // The one accent on the surface: the line the board ends on.
        GUI.color = ToColor(ResultChromeTheme.Accent, 0.55f * plate);
        GUI.DrawTexture(new Rect(originX, originY + grid.Height - ResultChromeTheme.FocusRule, grid.Width, ResultChromeTheme.FocusRule), backdrop);
    }

    // A theme token as the tint this renderer draws with: the same float triplets the offline preview and
    // the headless assertions read, so the picture and the game cannot drift apart.
    private static Color ToColor(ResultInk ink, float alpha)
        => new Color(ink.R, ink.G, ink.B, ink.A * (float.IsFinite(alpha) ? Mathf.Clamp01(alpha) : 1f));
    private static Texture2D Backdrop()
    {
        if (_backdrop != null && _backdrop.Pointer != IntPtr.Zero) return _backdrop;
        try { _backdrop = Texture2D.whiteTexture; } catch { _backdrop = null; }
        return _backdrop;
    }
}
