namespace Mnemosyne.UiTests;

/// <summary>The Crop tool: adjusting the frame, fixed shapes and straightening.</summary>
public class CropTests
{
    static Driver Start()
    {
        var app = new Driver(size: (1366, 768));
        app.NewImage(800, 600);
        app.Press("Ctrl+1"); // at 100% the mouse can point at every pixel
        app.Press("C");
        return app;
    }

    [UiFact]
    public void The_frame_can_be_adjusted()
    {
        using var app = Start();
        app.Drag([(100, 100), (400, 300)]);
        app.WaitStatus("Crop area 300 x 200");
        app.Drag([(400, 300), (500, 400)]); // the bottom right corner
        app.WaitStatus("Crop area 400 x 300");
        app.Drag([(100, 250), (150, 250)]); // the left side
        app.WaitStatus("Crop area 350 x 300");
        app.Drag([(300, 300), (700, 300)]); // the inside: stops at the edge of the picture
        app.Drag([(800, 250), (700, 250)]); // so the right side is there now
        app.WaitStatus("Crop area 250 x 300");
        app.Shot("crop-frame");
        app.Press("Shift+Down");
        app.Press("Esc");
        app.WaitStatus("Crop cancelled");
        app.Press("Enter");
        app.WaitStatus("Drag on the image to choose"); // Esc took the frame away
        app.Drag([(500, 500), (300, 400)]);
        app.Drag([(700, 200), (100, 100)]); // outside the frame: a new one
        app.WaitStatus("Crop area 600 x 100");
        app.Press("Enter");
        app.WaitStatus("Cropped to 600 x 100");
        app.Press("Ctrl+Z");
        Assert.Equal(800, app.Export().Width);
    }

    [UiFact]
    public void Shapes_and_straighten()
    {
        using var app = Start();
        app.Choose("option-shape", "Square (1:1)");
        app.WaitStatus("Crop area 600 x 600"); // shows right away
        app.Drag([(700, 600), (500, 400)]);
        app.WaitStatus("Crop area 400 x 400");
        app.Choose("option-shape", "Wide (16:9)");
        app.WaitStatus("Crop area 400 x 225");
        app.Shot("crop-wide");
        app.Press("Esc");
        app.Choose("option-shape", "Any shape");

        // A red bar that leans 10 degrees gets straight.
        app.Click("swatch-fg");
        app.Set("color-hex", "#ff0000");
        app.Click("dialog-ok");
        app.Press("U");
        app.Drag([(200, 280), (600, 320)]);
        app.Press("Ctrl+T");
        app.Set("option-turn", "10");
        app.Press("Enter");
        app.Click("option-apply");
        app.WaitStatus("Free Transform done");
        app.Press("C");
        app.Set("option-straighten", "10");
        app.Press("Enter");
        app.WaitStatus("turned 10°");
        app.Shot("crop-straighten");
        app.Click("option-crop");
        app.WaitStatus("Cropped to");
        app.Shot("crop-straight");
        var p = app.Export();
        int cx = p.Width / 2, cy = p.Height / 2;
        Assert.InRange(p.Width, 600, 700);
        Assert.Equal(("#ff0000", "#ff0000", "#ffffff", "#ffffff"), (p.At(cx - 195, cy), p.At(cx + 195, cy), p.At(cx - 195, cy - 24), p.At(cx + 195, cy + 24)));
        // No see-through corners.
        Assert.Equal(("#ffffff", "#ffffff"), (p.At(0, 0), p.At(p.Width - 1, p.Height - 1)));
    }
}
