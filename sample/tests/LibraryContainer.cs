using Godot;
namespace StoryGraphSdkTests;
[Tool]
public partial class LibraryContainer : Resource
{
    [Export] public Godot.Collections.Dictionary<string,Resource> Items {get;set;}=new();
}
