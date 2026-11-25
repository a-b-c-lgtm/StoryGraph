using Godot;
using StoryGraphKit;
using System.Collections.Generic;
namespace StoryGraphSdkTests;
public partial class TestItem : Resource,IStoryArgumentValidation
{
    public IEnumerable<string> ValidateStoryArgument(StoryCall call,string parameter){if(call.CommandId=="Fixture.ChangeTokens"&&call.Arguments[2].Integer<=0)yield return "Token count must be positive.";}
}
