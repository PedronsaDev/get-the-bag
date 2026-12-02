using System;
using System.Collections.Generic;
using System.IO;
using Project.Content;
using Project.Core.Input;
using Project.Definitions.Input;
using Project.Logging;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Project.Core.Editor
{
[CustomEditor(typeof(InputGlyphLibrary))]
internal class InputGlyphLibraryEditor : UnityEditor.Editor
{
    public const string DefaultAssetPath = "Assets/_Project/Data/Input/InputGlyphLibrary.asset";

    private const string KbmFolder = "Assets/_Project/Art/Sprites/Input/Keyboard & Mouse/Default";
    private const string XboxFolder = "Assets/_Project/Art/Sprites/Input/Xbox Series/Default";
    private const string PlayStationFolder = "Assets/_Project/Art/Sprites/Input/PlayStation Series/Default";

    public override VisualElement CreateInspectorGUI()
    {
        var root = new VisualElement();
        var library = (InputGlyphLibrary)target;

        var summaryBox = new VisualElement();
        summaryBox.style.paddingLeft = 10;
        summaryBox.style.paddingRight = 10;
        summaryBox.style.paddingTop = 8;
        summaryBox.style.paddingBottom = 8;
        summaryBox.style.marginBottom = 8;
        summaryBox.style.backgroundColor = new Color(0.16f, 0.19f, 0.24f, 0.5f);
        summaryBox.style.borderLeftWidth = 4;
        summaryBox.style.borderLeftColor = new Color(0.24f, 0.65f, 0.95f);

        var title = new Label("INPUT GLYPH LIBRARY (KENNEY SPRITES)");
        title.style.unityFontStyleAndWeight = FontStyle.Bold;
        title.style.fontSize = 12;
        summaryBox.Add(title);

        var countsLabel = new Label();
        countsLabel.style.marginTop = 2;
        countsLabel.style.fontSize = 11;
        summaryBox.Add(countsLabel);

        var previewRow = new VisualElement();
        previewRow.style.flexDirection = FlexDirection.Row;
        previewRow.style.flexWrap = Wrap.Wrap;
        previewRow.style.marginTop = 6;
        summaryBox.Add(previewRow);

        var rebuildBtn = new Button(() =>
        {
            PopulateFromKenneySprites(library);
            serializedObject.Update();
            RefreshSummary();
        })
        {
            text = "Rebuild From Kenney Input Sprites"
        };
        rebuildBtn.style.marginTop = 8;
        rebuildBtn.style.height = 26;
        rebuildBtn.style.unityFontStyleAndWeight = FontStyle.Bold;
        summaryBox.Add(rebuildBtn);

        root.Add(summaryBox);

        void RefreshSummary()
        {
            if (!library) return;
            library.InitializeLookup();

            int kbm = 0, xbox = 0, ps = 0;
            foreach (var entry in library.Entries)
            {
                switch (entry.DeviceFamily)
                {
                    case InputDeviceFamily.KeyboardMouse: kbm++; break;
                    case InputDeviceFamily.Xbox: xbox++; break;
                    case InputDeviceFamily.PlayStation: ps++; break;
                }
            }

            countsLabel.text = $"Total: {library.Entries.Count}  |  Keyboard/Mouse: {kbm}  |  Xbox: {xbox}  |  PlayStation: {ps}";

            previewRow.Clear();
            AddPreviewChip(previewRow, library, "F", "<Keyboard>/f", InputDeviceFamily.KeyboardMouse);
            AddPreviewChip(previewRow, library, "G", "<Keyboard>/g", InputDeviceFamily.KeyboardMouse);
            AddPreviewChip(previewRow, library, "R", "<Keyboard>/r", InputDeviceFamily.KeyboardMouse);
            AddPreviewChip(previewRow, library, "Xbox Y", "<Gamepad>/buttonNorth", InputDeviceFamily.Xbox);
            AddPreviewChip(previewRow, library, "PS Tri", "<Gamepad>/buttonNorth", InputDeviceFamily.PlayStation);
        }

        root.TrackSerializedObjectValue(serializedObject, _ => RefreshSummary());
        RefreshSummary();

        InspectorElement.FillDefaultInspector(root, serializedObject, this);
        return root;
    }

    private static void AddPreviewChip(
        VisualElement parent,
        InputGlyphLibrary library,
        string caption,
        string path,
        InputDeviceFamily family)
    {
        if (!library.TryGetSprite(path, family, out var sprite))
            return;

        var chip = new VisualElement();
        chip.style.flexDirection = FlexDirection.Row;
        chip.style.alignItems = Align.Center;
        chip.style.marginRight = 8;
        chip.style.marginBottom = 4;

        var img = new VisualElement();
        img.style.width = 24;
        img.style.height = 24;
        img.style.backgroundImage = new StyleBackground(sprite);
        img.style.marginRight = 4;
        chip.Add(img);

        var lbl = new Label(caption);
        lbl.style.fontSize = 10;
        chip.Add(lbl);

        parent.Add(chip);
    }

    [MenuItem("Tools/Input/Rebuild Input Glyph Library")]
    public static InputGlyphLibrary RebuildDefaultLibrary()
    {
        string dir = Path.GetDirectoryName(DefaultAssetPath);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            Directory.CreateDirectory(dir);

        var library = AssetDatabase.LoadAssetAtPath<InputGlyphLibrary>(DefaultAssetPath);
        if (!library)
        {
            library = ScriptableObject.CreateInstance<InputGlyphLibrary>();
            AssetDatabase.CreateAsset(library, DefaultAssetPath);
        }

        PopulateFromKenneySprites(library);
        WireIntoContentCatalog(library);
        AssetDatabase.SaveAssets();

        Selection.activeObject = library;
        return library;
    }

    public static void PopulateFromKenneySprites(InputGlyphLibrary library)
    {
        if (!library) return;

        var entries = new List<InputGlyphEntry>(120);
        int reimported = 0;

        void Add(InputDeviceFamily family, string controlPath, string folder, string baseFileName, string outlineFileName = null)
        {
            outlineFileName ??= $"{baseFileName}_outline";
            var filled = LoadOrConvertSprite($"{folder}/{baseFileName}.png", ref reimported);
            var outline = LoadOrConvertSprite($"{folder}/{outlineFileName}.png", ref reimported);
            if (!filled && !outline)
                return;

            entries.Add(new InputGlyphEntry
            {
                ControlPath = controlPath,
                DeviceFamily = family,
                Sprite = filled ? filled : outline,
                OutlineSprite = outline ? outline : filled
            });
        }

        // Keyboard letters A-Z
        for (char c = 'a'; c <= 'z'; c++)
            Add(InputDeviceFamily.KeyboardMouse, $"<Keyboard>/{c}", KbmFolder, $"keyboard_{c}");

        // Keyboard digits 0-9
        for (int d = 0; d <= 9; d++)
            Add(InputDeviceFamily.KeyboardMouse, $"<Keyboard>/{d}", KbmFolder, $"keyboard_{d}");

        // Function keys F1-F12
        for (int f = 1; f <= 12; f++)
            Add(InputDeviceFamily.KeyboardMouse, $"<Keyboard>/f{f}", KbmFolder, $"keyboard_f{f}");

        // Common Keyboard controls
        Add(InputDeviceFamily.KeyboardMouse, "<Keyboard>/space", KbmFolder, "keyboard_space");
        Add(InputDeviceFamily.KeyboardMouse, "<Keyboard>/tab", KbmFolder, "keyboard_tab");
        Add(InputDeviceFamily.KeyboardMouse, "<Keyboard>/escape", KbmFolder, "keyboard_escape");
        Add(InputDeviceFamily.KeyboardMouse, "<Keyboard>/enter", KbmFolder, "keyboard_enter");
        Add(InputDeviceFamily.KeyboardMouse, "<Keyboard>/backspace", KbmFolder, "keyboard_backspace");
        Add(InputDeviceFamily.KeyboardMouse, "<Keyboard>/leftShift", KbmFolder, "keyboard_shift");
        Add(InputDeviceFamily.KeyboardMouse, "<Keyboard>/rightShift", KbmFolder, "keyboard_shift");
        Add(InputDeviceFamily.KeyboardMouse, "<Keyboard>/leftCtrl", KbmFolder, "keyboard_ctrl");
        Add(InputDeviceFamily.KeyboardMouse, "<Keyboard>/rightCtrl", KbmFolder, "keyboard_ctrl");
        Add(InputDeviceFamily.KeyboardMouse, "<Keyboard>/leftAlt", KbmFolder, "keyboard_alt");
        Add(InputDeviceFamily.KeyboardMouse, "<Keyboard>/rightAlt", KbmFolder, "keyboard_alt");
        Add(InputDeviceFamily.KeyboardMouse, "<Keyboard>/upArrow", KbmFolder, "keyboard_arrow_up");
        Add(InputDeviceFamily.KeyboardMouse, "<Keyboard>/downArrow", KbmFolder, "keyboard_arrow_down");
        Add(InputDeviceFamily.KeyboardMouse, "<Keyboard>/leftArrow", KbmFolder, "keyboard_arrow_left");
        Add(InputDeviceFamily.KeyboardMouse, "<Keyboard>/rightArrow", KbmFolder, "keyboard_arrow_right");

        // Mouse
        Add(InputDeviceFamily.KeyboardMouse, "<Mouse>/leftButton", KbmFolder, "mouse_left");
        Add(InputDeviceFamily.KeyboardMouse, "<Mouse>/rightButton", KbmFolder, "mouse_right");
        Add(InputDeviceFamily.KeyboardMouse, "<Mouse>/middleButton", KbmFolder, "mouse_scroll");
        Add(InputDeviceFamily.KeyboardMouse, "<Mouse>/scroll", KbmFolder, "mouse_scroll_vertical");
        Add(InputDeviceFamily.KeyboardMouse, "<Mouse>/forwardButton", KbmFolder, "mouse_side_forward");
        Add(InputDeviceFamily.KeyboardMouse, "<Mouse>/backButton", KbmFolder, "mouse_side_back");

        // Xbox Series
        Add(InputDeviceFamily.Xbox, "<Gamepad>/buttonSouth", XboxFolder, "xbox_button_color_a", "xbox_button_a_outline");
        Add(InputDeviceFamily.Xbox, "<Gamepad>/buttonEast", XboxFolder, "xbox_button_color_b", "xbox_button_b_outline");
        Add(InputDeviceFamily.Xbox, "<Gamepad>/buttonWest", XboxFolder, "xbox_button_color_x", "xbox_button_x_outline");
        Add(InputDeviceFamily.Xbox, "<Gamepad>/buttonNorth", XboxFolder, "xbox_button_color_y", "xbox_button_y_outline");
        Add(InputDeviceFamily.Xbox, "<Gamepad>/leftShoulder", XboxFolder, "xbox_lb");
        Add(InputDeviceFamily.Xbox, "<Gamepad>/rightShoulder", XboxFolder, "xbox_rb");
        Add(InputDeviceFamily.Xbox, "<Gamepad>/leftTrigger", XboxFolder, "xbox_lt");
        Add(InputDeviceFamily.Xbox, "<Gamepad>/rightTrigger", XboxFolder, "xbox_rt");
        Add(InputDeviceFamily.Xbox, "<Gamepad>/leftStickPress", XboxFolder, "xbox_ls");
        Add(InputDeviceFamily.Xbox, "<Gamepad>/rightStickPress", XboxFolder, "xbox_rs");
        Add(InputDeviceFamily.Xbox, "<Gamepad>/dpad/up", XboxFolder, "xbox_dpad_up");
        Add(InputDeviceFamily.Xbox, "<Gamepad>/dpad/down", XboxFolder, "xbox_dpad_down");
        Add(InputDeviceFamily.Xbox, "<Gamepad>/dpad/left", XboxFolder, "xbox_dpad_left");
        Add(InputDeviceFamily.Xbox, "<Gamepad>/dpad/right", XboxFolder, "xbox_dpad_right");
        Add(InputDeviceFamily.Xbox, "<Gamepad>/start", XboxFolder, "xbox_button_menu");
        Add(InputDeviceFamily.Xbox, "<Gamepad>/select", XboxFolder, "xbox_button_view");

        // PlayStation Series
        Add(InputDeviceFamily.PlayStation, "<Gamepad>/buttonSouth", PlayStationFolder, "playstation_button_color_cross", "playstation_button_cross_outline");
        Add(InputDeviceFamily.PlayStation, "<Gamepad>/buttonEast", PlayStationFolder, "playstation_button_color_circle", "playstation_button_circle_outline");
        Add(InputDeviceFamily.PlayStation, "<Gamepad>/buttonWest", PlayStationFolder, "playstation_button_color_square", "playstation_button_square_outline");
        Add(InputDeviceFamily.PlayStation, "<Gamepad>/buttonNorth", PlayStationFolder, "playstation_button_color_triangle", "playstation_button_triangle_outline");
        Add(InputDeviceFamily.PlayStation, "<Gamepad>/leftShoulder", PlayStationFolder, "playstation_trigger_l1");
        Add(InputDeviceFamily.PlayStation, "<Gamepad>/rightShoulder", PlayStationFolder, "playstation_trigger_r1");
        Add(InputDeviceFamily.PlayStation, "<Gamepad>/leftTrigger", PlayStationFolder, "playstation_trigger_l2");
        Add(InputDeviceFamily.PlayStation, "<Gamepad>/rightTrigger", PlayStationFolder, "playstation_trigger_r2");
        Add(InputDeviceFamily.PlayStation, "<Gamepad>/leftStickPress", PlayStationFolder, "playstation_button_l3");
        Add(InputDeviceFamily.PlayStation, "<Gamepad>/rightStickPress", PlayStationFolder, "playstation_button_r3");
        Add(InputDeviceFamily.PlayStation, "<Gamepad>/dpad/up", PlayStationFolder, "playstation_dpad_up");
        Add(InputDeviceFamily.PlayStation, "<Gamepad>/dpad/down", PlayStationFolder, "playstation_dpad_down");
        Add(InputDeviceFamily.PlayStation, "<Gamepad>/dpad/left", PlayStationFolder, "playstation_dpad_left");
        Add(InputDeviceFamily.PlayStation, "<Gamepad>/dpad/right", PlayStationFolder, "playstation_dpad_right");
        Add(InputDeviceFamily.PlayStation, "<Gamepad>/start", PlayStationFolder, "playstation4_button_options");
        Add(InputDeviceFamily.PlayStation, "<Gamepad>/select", PlayStationFolder, "playstation4_button_share");

        Undo.RecordObject(library, "Rebuild Input Glyph Library");
        library.SetEntries(entries);
        EditorUtility.SetDirty(library);

        AppLog.Log(LogChannel.Editor,
            $"[InputGlyphLibrary] Populated {entries.Count} glyph entries ({reimported} PNGs converted to Sprite import).",
            library);
    }

    private static Sprite LoadOrConvertSprite(string assetPath, ref int reimported)
    {
        if (!File.Exists(assetPath))
            return null;

        var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
        if (importer && importer.textureType != TextureImporterType.Sprite)
        {
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.SaveAndReimport();
            reimported++;
        }

        var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(assetPath);
        if (sprite)
            return sprite;

        // Handles PNGs previously imported with SpriteImportMode.Multiple (single slice sub-asset).
        var subAssets = AssetDatabase.LoadAllAssetsAtPath(assetPath);
        for (int i = 0; i < subAssets.Length; i++)
        {
            if (subAssets[i] is Sprite subSprite)
                return subSprite;
        }

        return null;
    }

    private static void WireIntoContentCatalog(InputGlyphLibrary library)
    {
        var catalog = Resources.Load<ContentCatalog>(ContentCatalog.ResourcePath);
        if (!catalog)
        {
            AppLog.LogWarning(LogChannel.Editor, $"[InputGlyphLibrary] Could not find ContentCatalog at Resources/{ContentCatalog.ResourcePath}.");
            return;
        }

        var so = new SerializedObject(catalog);
        so.FindProperty("_inputGlyphLibrary").objectReferenceValue = library;
        so.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(catalog);
    }
}
}
