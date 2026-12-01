using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Godot;
namespace StoryGraphKit;

/// <summary>Generated command metadata and typed dispatch; validate authoring data before invoking game code.</summary>
public static partial class StoryCommandRegistry
{
    public sealed record Parameter(string Name,Type ParameterType);
    public sealed record Signature(Type Provider,Type ReturnType,bool IsStatic,bool Query,bool Listed,
        Parameter[] AllParameters,Func<GodotObject,bool> IsProvider,
        Func<GodotObject?,StoryCall,CancellationToken,StoryInvocationContext?,ValueTask<object?>> Dispatch,
        string Help="",string Preview="")
    {
        public Parameter[] Arguments {get;}=AllParameters.Where(p=>p.ParameterType!=typeof(CancellationToken)&&p.ParameterType!=typeof(StoryInvocationContext)).ToArray();
    }
    static readonly Lazy<IReadOnlyDictionary<string,Signature>> CachedCommands=new(Build);
    static readonly Lazy<Task> Preparation=new(()=>Task.Run(()=>{
        long start=System.Diagnostics.Stopwatch.GetTimestamp();_ =Commands;
        PreparationMilliseconds=System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }));
    public static IReadOnlyDictionary<string,Signature> Commands=>CachedCommands.Value;
    /// <summary>Whether command discovery has completed in this process.</summary>
    public static bool IsPrepared=>CachedCommands.IsValueCreated;
    public static double PreparationMilliseconds {get;private set;}
    // Generated metadata only: no Godot objects, nodes, or scene data on this worker.
    public static Task PrepareAsync()=>Preparation.Value;
    // Required implementation is supplied by the source generator in each consumer build.
    // A missing build import fails compilation instead of silently shipping an empty catalog.
    private static partial Dictionary<string,Signature> Build();
    public static Parameter[] Parameters(Signature signature)=>signature.Arguments;
    public static object ConvertArgument(StoryArgument argument,Type type)
    {
        object value=argument.Value();
        if(type==typeof(string)&&value is Resource resource)
            value=resource switch
            {
                CharacterDefinition character=>character.Id,
                StorySceneReference reference=>reference.Id,
                FactDefinition fact=>fact.Id,
                _=>throw new InvalidOperationException("This resource cannot be used as a scene binding.")
            };
        if(type.IsEnum&&value is string text&&Enum.TryParse(type,text,false,out var option)&&Enum.IsDefined(type,option!))return option!;
        if(value is double number&&(!double.IsFinite(number)||type==typeof(float)&&Math.Abs(number)>float.MaxValue))
            throw new InvalidOperationException("Invalid numeric parameter: "+argument.Parameter);
        if(type.IsInstanceOfType(value))return value;
        if((type==typeof(double)||type==typeof(float)||type==typeof(int))&&(value is double||value is int))
        {
            double numeric=System.Convert.ToDouble(value);
            if(type==typeof(int)&&(numeric!=Math.Truncate(numeric)||numeric<int.MinValue||numeric>int.MaxValue))
                throw new InvalidOperationException("Invalid integer parameter: "+argument.Parameter);
            return System.Convert.ChangeType(value,type,System.Globalization.CultureInfo.InvariantCulture);
        }
        throw new InvalidOperationException("Parameter "+argument.Parameter+" requires "+type.Name+".");
    }
    public static List<string> Errors(StoryCall? call)
    {
        var errors=new List<string>();
        if(call==null||!Commands.TryGetValue(call.CommandId,out var signature))
        {
            errors.Add("Select a registered C# command.");return errors;
        }
        var parameters=signature.Arguments;
        if(call.Arguments.Count!=parameters.Length)
        {
            errors.Add(call.CommandId+": argument count does not match its C# signature.");return errors;
        }
        for(int i=0;i<parameters.Length;i++)
        {
            try
            {
                if(call.Arguments[i]==null||call.Arguments[i].Parameter!=parameters[i].Name)
                    throw new InvalidOperationException("Parameter names do not match the C# signature.");
                var argument=call.Arguments[i];
                if(argument.Input is {} input){
                    var type=parameters[i].ParameterType;
                    bool valid=input.Kind switch{
                        StoryArgument.ValueKind.Text=>type==typeof(string)||type.IsEnum,
                        StoryArgument.ValueKind.Boolean=>type==typeof(bool),
                        StoryArgument.ValueKind.Integer=>type==typeof(int)||type==typeof(float)||type==typeof(double),
                        StoryArgument.ValueKind.Number=>type==typeof(double)||type==typeof(float),
                        StoryArgument.ValueKind.Vector=>type==typeof(Vector2),StoryArgument.ValueKind.Colour=>type==typeof(Color),
                        StoryArgument.ValueKind.Reference=>type==typeof(string)||type.Name==input.ResourceType||type==typeof(Resource)||type.IsInterface,
                        _=>false};
                    if(!valid)throw new InvalidOperationException("Graph input type does not match parameter "+argument.Parameter);
                }else ConvertArgument(argument,parameters[i].ParameterType);
                if(!call.Arguments.Any(a=>a?.Input!=null)&&call.Arguments[i].Reference is IStoryArgumentValidation validation)foreach(var error in validation.ValidateStoryArgument(call,parameters[i].Name!))errors.Add(call.CommandId+": "+error);
            }
            catch(Exception error){errors.Add(call.CommandId+": "+error.Message);}
        }
        return errors;
    }
    public static async Task<object?> Invoke(StoryCall call,IEnumerable<GodotObject> providers,CancellationToken cancellation=default,StoryInvocationContext? context=null)
    {
        cancellation.ThrowIfCancellationRequested();
        var errors=Errors(call);
        if(errors.Count>0)throw new InvalidOperationException(string.Join("\n",errors));
        var signature=Commands[call.CommandId];GodotObject? target=null;
        if(!signature.IsStatic)
        {
            var candidates=providers.Where(p=>GodotObject.IsInstanceValid(p)&&signature.IsProvider(p)).Distinct().ToArray();
            if(candidates.Length!=1)throw new InvalidOperationException(candidates.Length==0?"No scene provider for "+call.CommandId:"Ambiguous scene providers for "+call.CommandId+". Bind one coordinator for this command type.");
            target=candidates[0];
        }
        return await signature.Dispatch(target,call,cancellation,context);
    }
    public static object? Evaluate(StoryCall call,IEnumerable<GodotObject> providers,StoryInvocationContext? context=null)
    {
        if(string.IsNullOrWhiteSpace(call.CommandId)||!Commands.TryGetValue(call.CommandId,out var signature)||!signature.Query)
            throw new InvalidOperationException("Only a registered read-only query may be evaluated as a condition/text value.");
        var task=Invoke(call,providers,context:context);
        if(!task.IsCompleted)throw new InvalidOperationException("Queries must complete synchronously.");
        return task.GetAwaiter().GetResult();
    }
}
