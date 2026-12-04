namespace BakkahHolding.Application.Interfaces;

/// <summary>What the home page hero shows behind its headline.</summary>
public class HeroMediaSettings
{
    public const string ModeImage = "image";
    public const string ModeSlideshow = "slideshow";
    public const string ModeVideo = "video";

    public string Mode { get; set; } = ModeImage;

    /// <summary>Single background image (mode = image). Null = the built-in default photo.</summary>
    public string? BackgroundImage { get; set; }

    /// <summary>Slides in display order (mode = slideshow).</summary>
    public List<HeroSlide> Slides { get; set; } = new();

    /// <summary>Seconds each slide stays on screen.</summary>
    public int SlideIntervalSeconds { get; set; } = 6;

    /// <summary>Self-hosted video file (mode = video), e.g. /images/hero/videos/x.mp4.</summary>
    public string? VideoPath { get; set; }

    /// <summary>Still image shown while the video loads, and instead of it on phones in data-saver mode.</summary>
    public string? VideoPoster { get; set; }

    /// <summary>Darkness of the overlay behind the headline, 0-90 (%).</summary>
    public int OverlayPercent { get; set; } = 70;

    /// <summary>Slow zoom ("Ken Burns") on images and slides.</summary>
    public bool KenBurns { get; set; } = true;

    /// <summary>The mode that can actually be shown with the media that has been uploaded.</summary>
    public string EffectiveMode => Mode switch
    {
        ModeSlideshow when Slides.Count > 0 => ModeSlideshow,
        ModeVideo when !string.IsNullOrEmpty(VideoPath) => ModeVideo,
        _ => ModeImage
    };
}

public class HeroSlide
{
    public string Image { get; set; } = string.Empty;
    /// <summary>Optional small caption shown on the slide (e.g. "Gulshan 2 · Luxury residences").</summary>
    public string? Caption { get; set; }
    /// <summary>Optional link for the caption (e.g. a property or search page).</summary>
    public string? Link { get; set; }
}
