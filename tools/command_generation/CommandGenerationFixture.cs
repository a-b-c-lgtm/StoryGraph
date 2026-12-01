using Godot;
using StoryGraphKit;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace StoryGraphGeneratorTests;

internal enum GenerationMode { First, Second = 2, Negative = -1, Alias = First }
internal interface IGenerationPayload : IStoryArgumentValidation { }
internal partial class GenerationPayload : Resource, IGenerationPayload
{
    public IEnumerable<string> ValidateStoryArgument(StoryCall call,string parameter) => Array.Empty<string>();
}
internal partial class GenerationProvider : RefCounted
{
    public int Calls;
    public readonly TaskCompletionSource<int> Pending = new();
    [StoryCallable("Generated.Sync", true, Help="Generated help", Preview="Generated preview", Listed=false)]
    public string Echo(string @value) { Calls++; return value; }
    [StoryCallable("Generated.Async")]
    public async Task<int> Async(int value, CancellationToken cancellation) { await Task.Yield(); cancellation.ThrowIfCancellationRequested(); return value+1; }
    [StoryCallable("Generated.Wait")]
    public Task<int> Wait(CancellationToken cancellation) => Pending.Task;
    [StoryCallable("Generated.Void")]
    public void Change() => Calls++;
    [StoryCallable("Generated.Throw")]
    public void Throw() => throw new ApplicationException("direct failure");
    [StoryCallable("Generated.Types")]
    public bool Types(bool flag,int count,float small,double large,Vector2 position,Color tint,GenerationMode mode,GenerationPayload payload,IGenerationPayload entry,StoryInvocationContext context,CancellationToken cancellation)
        => flag && count==7 && small==1.5f && large==2.5 && position==new Vector2(3,4) && tint==Colors.Red && mode==GenerationMode.Second && ReferenceEquals(payload,entry) && context.OperationId=="operation" && !cancellation.IsCancellationRequested;
    [StoryCallable("Generated.Static",true)]
    public static int Static(int value) => value*2;
}

public partial class CommandGenerationFixture : Node
{
    int checks;
    void Check(bool condition,string message) { if(!condition)throw new Exception(message); checks++; GD.Print("PASS · "+message); }
    public override void _Ready() => Callable.From(Run).CallDeferred();
    async void Run()
    {
        try { await Verify(); GD.Print($"COMMAND GENERATION PASSED · {checks} checks"); }
        catch(Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); return; }
        Callable.From(Finish).CallDeferred();
    }
    void Finish() { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); GetTree().Quit(); }
    async Task Verify()
    {
        using var provider=new GenerationProvider(); using var other=new GenerationProvider();
        var providers=new GodotObject[]{provider};
        var sync=new StoryCall{CommandId="Generated.Sync"}; sync.Arguments[0].Text="hello";
        var signature=StoryCommandRegistry.Commands[sync.CommandId];
        Check(signature.ReturnType==typeof(string)&&signature.Query&&!signature.Listed&&signature.Help=="Generated help"&&signature.Preview=="Generated preview","Generated metadata preserves query, visibility, help, preview and return type");
        Check(signature.Arguments[0].Name=="value"&&signature.Arguments[0].ParameterType==typeof(string),"Escaped C# parameter names retain the serialized parameter identity");
        Check((string?)StoryCommandRegistry.Evaluate(sync,providers)=="hello"&&provider.Calls==1,"Synchronous generated queries complete immediately");
        Check((string?)await StoryCommandRegistry.Invoke(sync,new GodotObject[]{provider,provider})=="hello"&&provider.Calls==2,"Duplicate registrations invoke one bound instance once");
        try { await StoryCommandRegistry.Invoke(sync,Array.Empty<GodotObject>()); Check(false,"Missing provider was accepted"); } catch(InvalidOperationException error) { Check(error.Message.Contains("No scene provider"),"Generated dispatch rejects a missing provider"); }
        try { await StoryCommandRegistry.Invoke(sync,new GodotObject[]{provider,other}); Check(false,"Ambiguous provider was accepted"); } catch(InvalidOperationException error) { Check(error.Message.Contains("Ambiguous"),"Generated dispatch rejects ambiguous providers"); }
        var stat=new StoryCall{CommandId="Generated.Static"};stat.Arguments[0].Integer=9;
        Check((int?)StoryCommandRegistry.Evaluate(stat,Array.Empty<GodotObject>())==18,"Static generated queries require no scene provider");
        var change=new StoryCall{CommandId="Generated.Void"};
        Check(await StoryCommandRegistry.Invoke(change,providers)==null&&provider.Calls==3,"Void commands complete without a return value");
        var asyncCall=new StoryCall{CommandId="Generated.Async"};asyncCall.Arguments[0].Integer=41;
        Check(asyncCall.Arguments.Count==1&&(int?)await StoryCommandRegistry.Invoke(asyncCall,providers)==42,"Task<T> dispatch awaits the typed result and injects cancellation");
        using var cancellation=new CancellationTokenSource();
        var wait=StoryCommandRegistry.Invoke(new(){CommandId="Generated.Wait"},providers,cancellation.Token);cancellation.Cancel();
        try { await wait; Check(false,"Cancellation was ignored"); } catch(OperationCanceledException) { Check(!provider.Pending.Task.IsCompleted,"Cancellation stops awaiting a provider that ignores its token"); }
        int calls=provider.Calls;
        try { await StoryCommandRegistry.Invoke(change,providers,cancellation.Token); Check(false,"Canceled command was invoked"); } catch(OperationCanceledException) { Check(provider.Calls==calls,"Already canceled invocation never calls game code"); }
        try { await StoryCommandRegistry.Invoke(new(){CommandId="Generated.Throw"},providers); Check(false,"Provider failure was swallowed"); } catch(ApplicationException error) { Check(error.Message=="direct failure","Provider exceptions propagate without reflection wrappers"); }
        var types=new StoryCall{CommandId="Generated.Types"};
        Check(types.Arguments.Count==9,"Context and cancellation parameters stay out of authored arguments");
        types.Arguments[0].Boolean=true;types.Arguments[1].Integer=7;types.Arguments[2].Number=1.5;types.Arguments[3].Number=2.5;types.Arguments[4].Vector=new(3,4);types.Arguments[5].Colour=Colors.Red;types.Arguments[6].Text="Second";
        using var payload=new GenerationPayload();types.Arguments[7].Reference=payload;types.Arguments[8].Reference=payload;
        var context=new StoryInvocationContext("operation","execution","scope",new());
        Check((bool?)await StoryCommandRegistry.Invoke(types,providers,context:context)==true,"Typed dispatch preserves numbers, vectors, colors, enums, resources, interfaces and invocation context");
        try { await StoryCommandRegistry.Invoke(types,providers); Check(false,"Missing context was accepted"); } catch(InvalidOperationException error) { Check(error.Message.Contains("context is required"),"Context requirements are preserved"); }
        types.Arguments[6].Text="Unknown";Check(StoryCommandRegistry.Errors(types).Count>0,"Invalid enum arguments fail validation before dispatch");
        types.Arguments[6].Text="Second";types.Arguments[2].Number=double.PositiveInfinity;Check(StoryCommandRegistry.Errors(types).Count>0,"Invalid numeric arguments fail validation before dispatch");
        Check(LegacyFingerprint()==StoryRuntimeValidation.CommandFingerprint(),"Generated command metadata preserves the previous exported validation fingerprint exactly");
    }
    static string LegacyFingerprint()
    {
        var text=new StringBuilder("StoryGraph structural validation 1");
        var commands=typeof(StoryCallableAttribute).Assembly.GetTypes().SelectMany(type=>type.GetMethods(BindingFlags.Public|BindingFlags.Instance|BindingFlags.Static|BindingFlags.DeclaredOnly).Select(method=>(type,method,attribute:method.GetCustomAttribute<StoryCallableAttribute>()))).Where(command=>command.attribute!=null).OrderBy(command=>command.attribute!.Id,StringComparer.Ordinal);
        foreach(var command in commands)
        {
            Add(command.attribute!.Id);Add(command.type.FullName);Add(command.attribute.Query.ToString());Add(command.method.IsStatic.ToString());Add(command.method.ContainsGenericParameters.ToString());AddType(command.method.ReturnType);
            foreach(var parameter in command.method.GetParameters()) { Add(parameter.Name);Add(parameter.IsOut.ToString());AddType(parameter.ParameterType); }
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
        void Add(string? value)=>text.Append('|').Append(value?.Length??0).Append(':').Append(value);
        void AddType(Type type) { Add(type.FullName);if(!type.IsEnum)return;foreach(string name in Enum.GetNames(type)) { Add(name);Add(Enum.Format(type,Enum.Parse(type,name),"D")); } }
    }
}
