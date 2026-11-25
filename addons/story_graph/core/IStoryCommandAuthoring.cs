using Godot;
using System.Collections.Generic;
namespace StoryGraphKit;
/// <summary>Optional provider-owned scene validation. No effects or state mutation may occur here.
/// This keeps a consumer's requirements next to its commands instead of SDK command-name switches.</summary>
public interface IStoryCommandAuthoring
{
    IEnumerable<string> ValidateStoryCall(StoryCall call,Node scope);
}
