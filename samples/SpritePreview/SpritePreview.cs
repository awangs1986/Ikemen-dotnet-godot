using System;
using System.IO;
using Godot;
using Ikemen.Core.Animation;
using Ikemen.Godot;

public partial class SpritePreview : VBoxContainer
{
    private readonly SpriteActionImporter importer = new();
    private readonly LineEdit root = new(), definition = new(), config = new();
    private readonly SpinBox action = Number(0, 0, int.MaxValue), palette = Number(1, 1, 256), zoom = Number(8, 1, 16);
    private readonly CheckButton mirror = new() { Text = "面向左" };
    private readonly Label status = new(), frame = new();
    private readonly Sprite2D sprite = new();
    private readonly FileDialog choose = new() { FileMode = FileDialog.FileModeEnum.OpenFile, Access = FileDialog.AccessEnum.Filesystem,
        Title = "选择角色 DEF", Filters = new[] { "*.def ; 角色定义" } };
    private readonly FileDialog save = new() { FileMode = FileDialog.FileModeEnum.SaveFile, Access = FileDialog.AccessEnum.Filesystem,
        Title = "保存角色动作纹理", Filters = new[] { "*.res ; Godot 资源" }, CurrentFile = "character-action.res" };
    private bool playing;
    private long tick;
    private AirCursor? cursor;

    public override void _Ready()
    {
        root.Name = "GameRoot";
        zoom.Name = "PixelZoom";
        palette.Name = "PaletteSlot";
        status.Name = "ImportStatus";
        AddField("游戏根目录", root);
        var line = AddField("角色 DEF", definition);
        ButtonOn(line, "选择 DEF", () => choose.PopupCenteredRatio(0.75f));
        AddField("游戏配置", config);
        line = new HBoxContainer();
        AddChild(line);
        AddNumber(line, "AIR 动作", action);
        AddNumber(line, "调色板", palette);
        ButtonOn(line, "载入 / 重载", LoadSelection);
        ButtonOn(line, "保存资源", () => { if (importer.Current != null) save.PopupCenteredRatio(0.75f); });
        var viewport = new SubViewport { Size = new(320, 240), RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        AddChild(viewport);
        viewport.AddChild(new ColorRect { Color = Color.Color8(20, 28, 36), Size = new(320, 240) });
        viewport.AddChild(sprite);
        var canvas = new TextureRect { Texture = viewport.GetTexture(), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, TextureFilter = TextureFilterEnum.Nearest,
            SizeFlagsVertical = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(320,240) };
        AddChild(canvas);
        line = new HBoxContainer();
        AddChild(line);
        ButtonOn(line, "回到首帧", ResetCursor);
        ButtonOn(line, "下一帧", () => { playing = false; Next(); });
        ButtonOn(line, "播放 / 暂停", () => playing = !playing);
        line.AddChild(mirror);
        AddNumber(line, "缩放", zoom);
        AddChild(frame);
        status.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        AddChild(status);
        AddChild(choose);
        AddChild(save);
        choose.FileSelected += OnDefSelected;
        save.FileSelected += path =>
        {
            if (importer.Current is not {} current) return;
            var result = ResourceSaver.Save(current.Frames, path);
            status.Text = result == Error.Ok ? $"已保存 {path}" : $"保存失败 {result}";
        };
        zoom.ValueChanged += _ => DrawCurrent();
        mirror.Toggled += _ => DrawCurrent();
        root.Text = DemoRoot();
        definition.Text = "chars/prism/prism.def";
        config.Text = "preview.ini";
        LoadSelection();
    }

    private void OnDefSelected(string path)
    {
        DirectoryInfo? folder = new FileInfo(path).Directory;
        while (folder != null && !folder.Name.Equals("chars", StringComparison.OrdinalIgnoreCase)) folder = folder.Parent;
        string selectedRoot = folder?.Parent?.FullName ?? Path.GetDirectoryName(path)!;
        if (!string.Equals(root.Text, selectedRoot, StringComparison.Ordinal))
            config.Text = File.Exists(Path.Combine(selectedRoot, "save/config.ini")) ? "save/config.ini" : "";
        root.Text = selectedRoot;
        definition.Text = Path.GetRelativePath(selectedRoot, path);
        action.Value = 0;
        palette.Value = 1;
        LoadSelection();
    }

    private void LoadSelection()
    {
        try
        {
            var next = importer.Reload(root.Text, definition.Text, string.IsNullOrWhiteSpace(config.Text) ? null : config.Text,
                (int)action.Value, (int)palette.Value);
            status.Text = $"{next.Name}  ·  可选调色板 {string.Join(", ", next.PaletteSlots)}";
            ResetCursor();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException
            or InvalidDataException or Ikemen.Core.Content.CharacterImportException)
        {
            status.Text = error.Message;
        }
    }

    private void ResetCursor()
    {
        playing = false;
        tick = -1;
        cursor = importer.Current?.Action.CreateCursor();
        Next();
    }

    public override void _PhysicsProcess(double delta) { if (playing) Next(); }

    private void Next()
    {
        if (cursor == null) return;
        cursor.Advance();
        tick++;
        DrawCurrent();
    }

    private void DrawCurrent()
    {
        if (cursor?.Presented.Element is not {} element || importer.Current is not {} current)
        {
            sprite.Texture = null;
            frame.Text = "空动作";
            return;
        }
        var local = current.Frames.GetMeta("localcoord").AsVector2I();
        SpriteActionImporter.Present(sprite, current.Frames, cursor.Presented.ElementIndex, new Vector2(160,120),
            mirror.ButtonPressed ? -1 : 1, 320f / local.X * (float)zoom.Value);
        frame.Text = $"Tick {tick}   ·   AIR 元素 {cursor.Presented.ElementIndex + 1}   ·   精灵 {element.Group},{element.Number}   ·   {element.Source}:{element.SourceLine}";
    }

    private HBoxContainer AddField(string text, LineEdit edit)
    {
        var line = new HBoxContainer();
        AddChild(line);
        line.AddChild(new Label { Text = text, CustomMinimumSize = new Vector2(80,0) });
        edit.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        line.AddChild(edit);
        return line;
    }

    private static SpinBox Number(int value, int min, int max) => new() { MinValue = min, MaxValue = max, Value = value, Step = 1 };
    private static void AddNumber(HBoxContainer line, string text, SpinBox value)
    {
        line.AddChild(new Label { Text = text });
        line.AddChild(value);
    }
    private static void ButtonOn(HBoxContainer line, string text, Action onClick)
    {
        var button = new Button { Text = text };
        button.Pressed += onClick;
        line.AddChild(button);
    }

    private static string DemoRoot()
    {
        var project = ProjectSettings.GlobalizePath("res://fixture");
        if (File.Exists(Path.Combine(project, "preview.ini"))) return project;
        // The developer importer accepts files from disk. Exported consumers
        // can still open this demo using source files embedded at build time.
        var assembly = typeof(SpritePreview).Assembly;
        string folder = ProjectSettings.GlobalizePath("user://palette-study/" + assembly.ManifestModule.ModuleVersionId);
        foreach (var name in new[] { "preview.ini", "chars/prism/prism.def", "chars/prism/prism.sff", "chars/prism/prism.air" })
        {
            string path = Path.Combine(folder, name);
            if (File.Exists(path)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var data = assembly.GetManifestResourceStream("SpritePreview.fixture." + name.Replace('/', '.'))
                ?? throw new FileNotFoundException(name);
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var output = File.Create(temporary)) data.CopyTo(output);
                try { File.Move(temporary, path); }
                catch (IOException) when (File.Exists(path)) { }
            }
            finally { File.Delete(temporary); }
        }
        return folder;
    }
}
