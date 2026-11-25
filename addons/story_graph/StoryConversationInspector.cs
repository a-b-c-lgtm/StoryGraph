#if TOOLS
using Godot;
namespace StoryGraphKit.Editor;
[Tool]
public partial class StoryConversationInspector : EditorInspectorPlugin,ISerializationListener
{
    readonly StoryEditorSignals _signals=new();
    public void ReleaseControls()=>_signals.Clear();
    public void OnBeforeSerialize()=>ReleaseControls();
    public void OnAfterDeserialize(){}
    public StoryGraphPlugin Plugin {get;set;}=null!;
    public override bool _CanHandle(GodotObject obj)=>obj is StorySession||StoryHostIntegration.Current.HandlesInspector(obj);
    public override void _ParseBegin(GodotObject obj){
        if(obj is StorySession host){AddHostHelp(host);return;}
        var box=new VBoxContainer{Name="StoryConversation"};AddCustomControl(box);
        box.AddChild(new Label{Text="STORY CONVERSATION",Modulate=Colors.Aquamarine});
        var graph=StoryGraphPlugin.DefinitionFor(obj)?.Graph;
        if(graph!=null){
            box.AddChild(new Label{Text=graph.Title,AutowrapMode=TextServer.AutowrapMode.WordSmart});
            box.AddChild(new Label{Text=graph.ResourcePath,AutowrapMode=TextServer.AutowrapMode.WordSmart,Modulate=new Color(.7f,.75f,.8f)});
            var resource=new EditorResourcePicker{Name="ConversationGraph",BaseType="StoryGraph",EditedResource=graph,Editable=false};
            _signals.Connect(resource,EditorResourcePicker.SignalName.ResourceSelected,Callable.From<Resource,bool>((selected,_)=>{if(selected is StoryGraph story)Plugin.OpenGraph(story,obj);}));box.AddChild(resource);
            var open=new Button{Name="OpenStoryGraph",Text="Open conversation in Story Graph"};_signals.Connect(open,BaseButton.SignalName.Pressed,Callable.From(()=>Plugin.OpenGraph(graph,obj)));box.AddChild(open);
        }else{
            box.AddChild(new Label{Text=StoryHostIntegration.Current.EmptyHint(obj),AutowrapMode=TextServer.AutowrapMode.WordSmart});
            var create=new Button{Name="CreateStoryGraph",Text="Create and assign Story Graph…"};_signals.Connect(create,BaseButton.SignalName.Pressed,Callable.From(()=>Plugin.CreateFor(obj)));box.AddChild(create);
        }
        box.AddChild(new HSeparator());
    }
    void AddHostHelp(StorySession host){
        var box=new VBoxContainer{Name="StoryHostHelp"};AddCustomControl(box);
        var toggle=new Button{Name="Toggle",Text="Conversation host: setup and optional fields",ToggleMode=true,TooltipText="Explain adapters, defaults, and why properties may be empty."};box.AddChild(toggle);
        var details=new RichTextLabel{Name="Details",Visible=false,BbcodeEnabled=true,FitContent=true,ScrollActive=false,CustomMinimumSize=new Vector2(0,100)};box.AddChild(details);
        var adapter=host.Adapter??host.EffectiveAdapter;
        string adapterName=GodotObject.IsInstanceValid(adapter)?adapter.GetType().Name+(host.Adapter!=null?" (assigned scene node)":" (created by host factory)"):"built-in adapter (or subclass factory on scene entry)";
        if(host.Adapter!=null){
            var configure=new Button{Name="InspectStoryAdapter",Text="Configure assigned adapter"};
            _signals.Connect(configure,BaseButton.SignalName.Pressed,Callable.From(()=>EditorInterface.Singleton.InspectObject(host.Adapter)));box.AddChild(configure);
        }
        details.Text="[b]Adapter in this scene:[/b] "+adapterName+"\n\n"+
            "Use a plain StorySession. Assign an adapter only for custom state/services; otherwise the built-in adapter is sufficient. Optional components configure dialogue surfaces, control targets, speaker sources and deferred effects independently. Empty alternative fields are valid.\n\n"+
            "[b]Adapter[/b] — Optional custom game integration. Empty uses the host's adapter factory.\n"+
            "[b]Persistent State[/b] — Built-in committed facts/completion IDs. Custom adapters may use another save store.\n"+
            "[b]Scope[/b] — Optional binding root; empty uses owning scene/parent according to the integration.\n"+
            "[b]Bindings[/b] — Optional scene reference lookup for command providers.\n"+
            "[b]Services[/b] — Optional transaction participant; effects belong to command providers.\n"+
            "[b]Command Providers[/b] — Extra command objects by relative NodePath. Adapters can register these automatically.\n\n"+
            "[b]Conversation Scene[/b] — Instantiate this dialogue layout; overrides View. An adapter can supply its default.\n"+
            "[b]View[/b] — Existing dialogue view; leave empty when instantiating Conversation Scene.\n"+
            "[b]Conversation Parent[/b] — Optional UI parent; empty uses the existing view parent or this host.\n"+
            "[b]Presentation Context[/b] — Optional shared name/portrait overrides. Empty creates a private context on first use.\n\n"+
            "Source comments and CONVERSATION_HOST.md in the SDK describe every property and adapter hook.";
        _signals.Connect(toggle,BaseButton.SignalName.Toggled,Callable.From<bool>(expanded=>details.Visible=expanded));
    }
}
#endif
