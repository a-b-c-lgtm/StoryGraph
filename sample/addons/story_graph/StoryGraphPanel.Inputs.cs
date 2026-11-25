using Godot;
using System.Collections.Generic;
using System.Linq;
namespace StoryGraphKit.Editor;
public partial class StoryGraphPanel
{
    readonly Dictionary<StoryInput,StoryArgument> _previewInputs=new();
    void BuildInputControls(){
#if TOOLS
        if(Graph==null||Graph.Inputs.Count==0)return;
        _facts.AddChild(new Label{Text="GRAPH INPUTS · sandbox only"});
        foreach(var input in Graph.Inputs){
            if(input==null)continue;
            if(!_previewInputs.TryGetValue(input,out var value))_previewInputs[input]=value=input.DefaultValue?.Copy()??new(){Kind=input.Kind,ResourceTypes=input.ResourceType};
            _facts.AddChild(new Label{Text=input.Name+" · "+input.Kind});
            bool disabled=_execution!=null;
            switch(input.Kind){
                case StoryArgument.ValueKind.Boolean:
                    var toggle=new CheckButton{ButtonPressed=value.Boolean,Disabled=disabled};Bind(toggle,BaseButton.SignalName.Toggled,Callable.From<bool>(v=>value.Boolean=v));_facts.AddChild(toggle);break;
                case StoryArgument.ValueKind.Integer:case StoryArgument.ValueKind.Number:
                    var number=new SpinBox{MinValue=-2147483648,MaxValue=2147483647,AllowGreater=true,AllowLesser=true,Step=input.Kind==StoryArgument.ValueKind.Integer?1:.01,Value=input.Kind==StoryArgument.ValueKind.Integer?value.Integer:value.Number,Editable=!disabled};
                    Bind(number,Range.SignalName.ValueChanged,Callable.From<double>(v=>{if(input.Kind==StoryArgument.ValueKind.Integer)value.Integer=(int)v;else value.Number=v;}));_facts.AddChild(number);break;
                case StoryArgument.ValueKind.Text:
                    var text=new LineEdit{Text=value.Text,Editable=!disabled};Bind(text,LineEdit.SignalName.TextChanged,Callable.From<string>(v=>value.Text=v));_facts.AddChild(text);break;
                case StoryArgument.ValueKind.Reference:
                    var picker=new EditorResourcePicker{BaseType=input.ResourceType,EditedResource=value.Reference,Editable=!disabled};Bind(picker,EditorResourcePicker.SignalName.ResourceChanged,Callable.From<Resource>(v=>value.Reference=v));_facts.AddChild(picker);break;
                default:
                    // Native Inspector handles vector/color controls without a parallel type editor.
                    var edit=new EditorResourcePicker{BaseType="StoryArgument",EditedResource=value,Editable=!disabled};
                    Bind(edit,EditorResourcePicker.SignalName.ResourceSelected,Callable.From<Resource,bool>((resource,_)=>EditorInterface.Singleton.InspectObject(resource)));Bind(edit,EditorResourcePicker.SignalName.ResourceChanged,Callable.From<Resource>(v=>{if(v is StoryArgument a)_previewInputs[input]=a;}));_facts.AddChild(edit);break;
            }
        }
#endif
    }
    IEnumerable<StoryInputValue> PreviewArguments()=>Graph!.Inputs.Select(input=>new StoryInputValue{Input=input,Value=_previewInputs[input]});
}
