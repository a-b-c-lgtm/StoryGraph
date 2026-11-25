#if TOOLS
using Godot;
using System.Collections.Generic;
namespace StoryGraphKit.Editor;
[Tool]
public partial class StoryGraphTranslationParser : EditorTranslationParserPlugin
{
    public override string[] _GetRecognizedExtensions()=>new[]{"tres"};
    public override Godot.Collections.Array<string[]> _ParseFile(string path){
        var result=new Godot.Collections.Array<string[]>();
        if(ResourceLoader.Load(path) is not StoryGraph root)return result;
        var seen=new HashSet<string>();
        void Add(string text,string source){if(!string.IsNullOrWhiteSpace(text)&&seen.Add(text))result.Add(new[]{text,"","",source});}
        foreach(var graph in StoryGraphCalls.Graphs(root))foreach(var beat in graph.Beats){
            if(beat?.Kind==StoryBeat.BeatKind.Dialogue)Add(beat.Text,graph.Title+" / "+beat.Heading);
            if(beat?.Kind==StoryBeat.BeatKind.Choice)foreach(var choice in beat.Choices)if(choice!=null)Add(choice.Text,graph.Title+" / "+beat.Heading);
        }
        return result;
    }
}
#endif
