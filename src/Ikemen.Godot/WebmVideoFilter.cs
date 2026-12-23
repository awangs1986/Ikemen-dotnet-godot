using System;
using System.IO;
using FFmpeg.AutoGen;
using Ikemen.Core;

namespace Ikemen.Godot;

/// <summary>Runs the background video's spatial filters on decoded FFmpeg frames.</summary>
internal sealed unsafe class WebmVideoFilter : IDisposable
{
    private AVFilterGraph* graph;
    private AVFilterContext* source;
    private AVFilterContext* sink;
    private AVFrame* output;

    public static string? Describe(StoryboardVideoLayer layer, int width, int height)
    {
        if (layer.Scale == StoryboardVideoScale.Native || width <= 0 || height <= 0) return null;
        if ((long)width * height > Array.MaxLength / 4)
            throw new InvalidDataException("The background video output cannot fit in an RGBA buffer.");

        string flag = layer.ScaleFilter switch
        {
            StoryboardVideoScaleFilter.FastBilinear => "fast_bilinear",
            StoryboardVideoScaleFilter.Bilinear => "bilinear",
            StoryboardVideoScaleFilter.Experimental => "experimental",
            StoryboardVideoScaleFilter.Neighbor => "neighbor",
            StoryboardVideoScaleFilter.Area => "area",
            StoryboardVideoScaleFilter.Bicublin => "bicublin",
            StoryboardVideoScaleFilter.Gauss => "gauss",
            StoryboardVideoScaleFilter.Sinc => "sinc",
            StoryboardVideoScaleFilter.Lanczos => "lanczos",
            StoryboardVideoScaleFilter.Spline => "spline",
            _ => "bicubic",
        };
        // Ikemen applies the authored resize to the game canvas, then treats the result
        // as a sprite. The pad must remain transparent through the RGBA conversion.
        string pad = $"pad={width}:{height}:(ow-iw)/2:(oh-ih)/2:color=black@0";
        string chain = layer.Scale switch
        {
            StoryboardVideoScale.Stretch => $"scale={width}:{height}:flags={flag}",
            StoryboardVideoScale.Fit => $"{AspectScale("decrease")},{pad}",
            StoryboardVideoScale.FitWidth =>
                $"scale={width}:-2:flags={flag}:force_divisible_by=2,crop={width}:min(ih\\,{height}):0:floor((ih-min(ih\\,{height}))/2),{pad}",
            StoryboardVideoScale.FitHeight =>
                $"scale=-2:{height}:flags={flag}:force_divisible_by=2,crop=min(iw\\,{width}):{height}:floor((iw-min(iw\\,{width}))/2):0,{pad}",
            StoryboardVideoScale.ZoomFill =>
                $"{AspectScale("increase")},crop={width}:{height}:floor((iw-{width})/2):floor((ih-{height})/2)",
            _ => throw new ArgumentOutOfRangeException(nameof(layer)),
        };
        return $"{chain},format=rgba";

        string AspectScale(string policy) =>
            $"scale={width}:{height}:flags={flag}:force_original_aspect_ratio={policy}:force_divisible_by=2";
    }

    public WebmVideoFilter(string description, AVFrame* first, AVRational timeBase)
    {
        graph = ffmpeg.avfilter_graph_alloc();
        if (graph == null) throw new OutOfMemoryException("Could not allocate the WebM filter graph.");
        try
        {
            source = CreateEndpoint("buffer", "in");
            ConfigureSource(first, timeBase);
            sink = CreateEndpoint("buffersink", "out");
            Link(description);
            output = ffmpeg.av_frame_alloc();
            if (output == null) throw new OutOfMemoryException("Could not allocate the filtered WebM frame.");
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private AVFilterContext* CreateEndpoint(string filterName, string name)
    {
        var filter = ffmpeg.avfilter_get_by_name(filterName);
        if (filter == null) throw new InvalidDataException($"FFmpeg does not include the {filterName} filter.");
        var context = ffmpeg.avfilter_graph_alloc_filter(graph, filter, name);
        if (context == null) throw new OutOfMemoryException($"Could not allocate the WebM {filterName} filter.");
        return context;
    }

    private void ConfigureSource(AVFrame* first, AVRational timeBase)
    {
        var parameters = ffmpeg.av_buffersrc_parameters_alloc();
        if (parameters == null) throw new OutOfMemoryException("Could not allocate the WebM source format.");
        try
        {
            parameters->width = first->width;
            parameters->height = first->height;
            parameters->format = first->format;
            var aspect = first->sample_aspect_ratio;
            parameters->sample_aspect_ratio = aspect.num > 0 && aspect.den > 0 ? aspect : new AVRational { num = 1, den = 1 };
            parameters->color_space = first->colorspace;
            parameters->color_range = first->color_range;
            parameters->time_base = timeBase;
            Check(ffmpeg.av_buffersrc_parameters_set(source, parameters), "set filter source format");
        }
        finally { ffmpeg.av_free(parameters); }
        Check(ffmpeg.avfilter_init_str(source, null), "initialize filter source");
    }

    private void Link(string description)
    {
        Check(ffmpeg.avfilter_init_str(sink, null), "initialize filter output");
        var inputs = ffmpeg.avfilter_inout_alloc();
        var outputs = ffmpeg.avfilter_inout_alloc();
        try
        {
            if (inputs == null || outputs == null)
                throw new OutOfMemoryException("Could not allocate the WebM filter endpoints.");
            inputs->name = ffmpeg.av_strdup("out");
            inputs->filter_ctx = sink;
            outputs->name = ffmpeg.av_strdup("in");
            outputs->filter_ctx = source;
            if (inputs->name == null || outputs->name == null)
                throw new OutOfMemoryException("Could not name the WebM filter endpoints.");
            Check(ffmpeg.avfilter_graph_parse_ptr(graph, description, &inputs, &outputs, null), "parse video filters");
            Check(ffmpeg.avfilter_graph_config(graph, null), "configure video filters");
        }
        finally
        {
            ffmpeg.avfilter_inout_free(&inputs);
            ffmpeg.avfilter_inout_free(&outputs);
        }
    }

    public AVFrame* Apply(AVFrame* decoded)
    {
        ffmpeg.av_frame_unref(output);
        Check(ffmpeg.av_buffersrc_write_frame(source, decoded), "filter video frame");
        Check(ffmpeg.av_buffersink_get_frame(sink, output), "read filtered video frame");
        return output;
    }

    private static void Check(int status, string operation) => FfmpegMediaInput.Check(status, "WebM", operation);

    public void Dispose()
    {
        if (output != null) { var frame = output; ffmpeg.av_frame_free(&frame); output = null; }
        if (graph != null) { var allocated = graph; ffmpeg.avfilter_graph_free(&allocated); graph = null; }
    }
}
