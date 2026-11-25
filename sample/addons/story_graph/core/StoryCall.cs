using Godot;
using System;
using System.Linq;
namespace StoryGraphKit;
[Tool,GlobalClass]
public partial class StoryCall : Resource
{
    string _commandId="";
    /// <summary>Registered StoryCallable ID. Selected directly; no separate command asset is needed.</summary>
    [Export] public string CommandId
    {
        get=>_commandId;
        set{if(_commandId==value)return;_commandId=value;CreateArguments();NotifyPropertyListChanged();EmitChanged();}
    }
    public override void _ValidateProperty(Godot.Collections.Dictionary property)
    {
        if(property["name"].AsString()==nameof(Help)){property["usage"]=(int)(PropertyUsageFlags.Editor|PropertyUsageFlags.ReadOnly);return;}
        if(property["name"].AsString()!=nameof(CommandId))return;
        property["hint"]=(int)PropertyHint.EnumSuggestion;
        property["hint_string"]=string.Join(",",StoryCommandRegistry.Commands.Where(pair=>pair.Value.Listed).Select(pair=>pair.Key).OrderBy(id=>id));
    }
    [Export] public string Help {get=>StoryCommandRegistry.Commands.TryGetValue(CommandId,out var signature)?signature.Help:"";set{}}
    [Export] public Godot.Collections.Array<StoryArgument> Arguments {get;set;}=new();
    [ExportToolButton("Refresh C# parameters")] public Callable RefreshParameters=>Callable.From(CreateArguments);
    void CreateArguments()
    {
        if(!StoryCommandRegistry.Commands.TryGetValue(CommandId,out var signature))return;
        var previous=Arguments;Arguments=new();
        foreach(var parameter in StoryCommandRegistry.Parameters(signature))
        {
            var old=previous.FirstOrDefault(a=>a?.Parameter==parameter.Name);
            if(old!=null){old.ResourceTypes=StoryHostIntegration.Current.ArgumentResourceTypes(parameter.ParameterType);Arguments.Add(old);continue;}
            var type=parameter.ParameterType;
            var argument=new StoryArgument
            {
                ResourceName=parameter.Name!,Parameter=parameter.Name!,ResourceTypes=StoryHostIntegration.Current.ArgumentResourceTypes(type),
                Kind=type==typeof(bool)?StoryArgument.ValueKind.Boolean:
                    type==typeof(int)?StoryArgument.ValueKind.Integer:
                    type==typeof(float)||type==typeof(double)?StoryArgument.ValueKind.Number:
                    type==typeof(Vector2)?StoryArgument.ValueKind.Vector:
                    type==typeof(Color)?StoryArgument.ValueKind.Colour:
                    (typeof(Resource).IsAssignableFrom(type)||typeof(IStoryArgumentValidation).IsAssignableFrom(type))?StoryArgument.ValueKind.Reference:StoryArgument.ValueKind.Text
            };
            if(type.IsEnum)argument.Text=Enum.GetNames(type).FirstOrDefault()??"";
            Arguments.Add(argument);
        }
        NotifyPropertyListChanged();EmitChanged();
    }
    public string Describe(){var text=(string.IsNullOrWhiteSpace(CommandId)?"<missing command>":CommandId)+"("+string.Join(", ",Arguments.Select(a=>a?.Describe()??"<missing argument>"))+")";if(StoryCommandRegistry.Commands.TryGetValue(CommandId,out var signature)&&signature.Preview.Length>0)text+=" · "+signature.Preview;return text;}
    public StoryCall Copy()
    {
        var copy=new StoryCall{ResourceName=ResourceName,ResourceLocalToScene=ResourceLocalToScene,CommandId=CommandId};
        copy.Arguments=new(Arguments.Select(a=>a==null?null!:a.Copy()));return copy;
    }
}
