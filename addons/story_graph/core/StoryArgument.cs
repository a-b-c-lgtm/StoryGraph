using Godot;
using System;
namespace StoryGraphKit;
[Tool,GlobalClass]
public partial class StoryArgument : Resource
{
    public enum ValueKind {Text,Number,Integer,Boolean,Reference,Vector,Colour}
    /// <summary>Optional graph-local input; overrides the literal fields.</summary>
    StoryInput? _input;
    [Export] public StoryInput? Input {get=>_input;set{if(_input==value)return;_input=value;NotifyPropertyListChanged();}}
    [Export] public string Parameter {get;set;}="";
    ValueKind _kind;
    [Export] public ValueKind Kind {get=>_kind;set{_kind=value;NotifyPropertyListChanged();}}
    [Export] public string Text {get;set;}="";
    [Export] public double Number {get;set;}
    [Export] public int Integer {get;set;}
    [Export] public bool Boolean {get;set;}
    [Export] public string ResourceTypes {get;set;}="Resource";
    [Export] public new Resource? Reference {get;set;}
    [Export] public Vector2 Vector {get;set;}
    [Export] public Color Colour {get;set;}=Colors.White;
    public object Value()=>Input!=null?throw new InvalidOperationException("Graph input must be resolved by its invocation: "+Input.Name):Kind switch{ValueKind.Text=>Text,ValueKind.Number=>Number,ValueKind.Integer=>Integer,ValueKind.Boolean=>Boolean,ValueKind.Vector=>Vector,ValueKind.Colour=>Colour,ValueKind.Reference=>Reference??throw new InvalidOperationException("Missing resource argument: "+Parameter),_=>throw new InvalidOperationException("Unknown argument type.")};
    public string Describe()=>Input!=null?"$"+Input.Name:Kind==ValueKind.Reference&&Reference is IStoryArgumentDescription description?description.DescribeStoryArgument():Kind==ValueKind.Reference?(Reference?.ResourceName.Length>0?Reference.ResourceName:Reference?.ResourcePath??"<missing reference>"):Value().ToString()??"";
    public StoryArgument Copy()=>new(){ResourceName=ResourceName,ResourceLocalToScene=ResourceLocalToScene,Parameter=Parameter,Input=Input,Kind=Kind,Text=Text,Number=Number,Integer=Integer,Boolean=Boolean,Reference=Reference,ResourceTypes=ResourceTypes,Vector=Vector,Colour=Colour};
    public override void _ValidateProperty(Godot.Collections.Dictionary p){string n=p["name"].AsString();if(n==nameof(Reference)){p["hint"]=(int)PropertyHint.ResourceType;p["hint_string"]=ResourceTypes;}bool hide=Input!=null&&n is nameof(Kind) or nameof(Text) or nameof(Number) or nameof(Integer) or nameof(Boolean) or nameof(Reference) or nameof(Vector) or nameof(Colour)||n switch{nameof(ResourceTypes)=>true,nameof(Vector)=>Kind!=ValueKind.Vector,nameof(Colour)=>Kind!=ValueKind.Colour,nameof(Text)=>Kind!=ValueKind.Text,nameof(Number)=>Kind!=ValueKind.Number,nameof(Integer)=>Kind!=ValueKind.Integer,nameof(Boolean)=>Kind!=ValueKind.Boolean,nameof(Reference)=>Kind!=ValueKind.Reference,_=>false};if(hide)p["usage"]=(int)PropertyUsageFlags.Storage;}
}

/// <summary>Optional read-only validation supplied by a consumer Resource used as a command argument.</summary>
public interface IStoryArgumentValidation
{
    System.Collections.Generic.IEnumerable<string> ValidateStoryArgument(StoryCall call,string parameter);
}

public interface IStoryArgumentDescription {string DescribeStoryArgument();}
