using Godot;
using System;
using System.Collections.Generic;
namespace StoryGraphKit.Editor;
public partial class StoryGraphPanel
{
    internal enum MenuAction {New=1,Open,Save,SaveAs,Inspect,Undo,Redo,Delete,Arrange,Validate,CurrentScene,Library,RefreshScene,ValidateScene,Locate,FrameAll,FrameStart,Rehearsal,Curved,Elbow,Straight}
    sealed record MenuEntry(PopupMenu Menu,int Index,Action Run,Func<bool> Enabled);
    readonly Dictionary<MenuAction,MenuEntry> _menuEntries=new();
    readonly Dictionary<string,PopupMenu> _commandMenus=new();
    Control _previewPanel=null!;MenuButton _addMenu=null!;bool _menusReady;
    internal PopupMenu CommandMenu(string name)=>_commandMenus[name];
    readonly HashSet<string> _buildingMenus=new();
    void InitializeMenus(){
        _buildingMenus.Clear();
        _previewPanel=GetNode<Control>(Rows+"Split/Preview");_playControl=GetNode<Button>(Preview+"Controls/Play");
        foreach(string name in new[]{"File","Edit","Scene","View"}){
            var popup=GetNode<MenuButton>(Rows+"MenuBar/"+name).GetPopup();_commandMenus[name]=popup;if(popup.ItemCount==0)_buildingMenus.Add(name);
            Bind(popup,PopupMenu.SignalName.AboutToPopup,new Callable(this,nameof(UpdateMenuStates)));Bind(popup,PopupMenu.SignalName.IdPressed,Callable.From<long>(id=>RunMenuAction((MenuAction)id)));
        }
        bool HasGraph()=>Graph!=null;
        void Item(string menu,string label,MenuAction id,Action run,Func<bool>? enabled=null,bool check=false){
            var popup=_commandMenus[menu];int index=popup.GetItemIndex((int)id);
            if(index<0){if(check)popup.AddCheckItem(label,(int)id);else popup.AddItem(label,(int)id);index=popup.ItemCount-1;}
            _menuEntries[id]=new(popup,index,run,enabled??(()=>true));
        }
        void Separator(string menu){if(_buildingMenus.Contains(menu))_commandMenus[menu].AddSeparator();}
        Item("File","New graph…",MenuAction.New,()=>RequestNew());
        Item("File","Open graph…",MenuAction.Open,()=>_openFile.PopupCenteredRatio(.7f));
        Separator("File");Item("File","Save",MenuAction.Save,Save,HasGraph);Item("File","Save as copy…",MenuAction.SaveAs,()=>ShowSaveFile(true),HasGraph);
        Separator("File");Item("File","Inspect graph resource",MenuAction.Inspect,()=>Inspect?.Invoke(Graph!),HasGraph);
        Item("Edit","Undo",MenuAction.Undo,()=>UndoEdit?.Invoke(),()=>CanUndo);
        Item("Edit","Redo",MenuAction.Redo,()=>RedoEdit?.Invoke(),()=>CanRedo);
        Separator("Edit");Item("Edit","Delete selected nodes",MenuAction.Delete,DeleteSelected,HasGraph);
        Item("Edit","Arrange nodes",MenuAction.Arrange,Arrange,HasGraph);
        Separator("Edit");Item("Edit","Validate graph and selected caller",MenuAction.Validate,()=>ValidateGraph(),HasGraph);
        Item("Scene","Browse current scene",MenuAction.CurrentScene,()=>SetLibraryMode(false),check:true);
        Item("Scene","Browse all graphs / Library",MenuAction.Library,()=>SetLibraryMode(true),check:true);
        Separator("Scene");Item("Scene","Refresh scene references",MenuAction.RefreshScene,RefreshBrowser);
        Item("Scene","Validate all scene bindings",MenuAction.ValidateScene,ValidateSceneContext,()=>_sceneContext.Available);
        Separator("Scene");Item("Scene","Select calling trigger in scene tree",MenuAction.Locate,LocateCaller,CanLocateCaller);
        Item("View","Frame entire graph",MenuAction.FrameAll,FrameAll,HasGraph);
        Item("View","Go to start",MenuAction.FrameStart,FrameStart,HasGraph);
        Separator("View");Item("View","Show rehearsal panel",MenuAction.Rehearsal,()=>{_previewPanel.Visible=!_previewPanel.Visible;UpdateMenuStates();},check:true);
        Separator("View");
        foreach(var pair in new[]{(MenuAction.Curved,StoryCanvas.WireKind.Curved),(MenuAction.Elbow,StoryCanvas.WireKind.Elbow),(MenuAction.Straight,StoryCanvas.WireKind.Straight)}){
            var style=pair.Item2;Item("View",style+" connections",pair.Item1,()=>{_canvas.Wires=style;Reconnect();UpdateMenuStates();},check:true);
        }
        _addMenu=GetNode<MenuButton>(Rows+"MenuBar/Add");var add=_addMenu.GetPopup();
        foreach(var kind in Enum.GetValues<StoryBeat.BeatKind>())if(add.GetItemIndex((int)kind)<0)add.AddItem(kind==StoryBeat.BeatKind.Relay?"Reroute (Relay)":kind==StoryBeat.BeatKind.CallGraph?"Call graph":kind.ToString(),(int)kind);
        Bind(add,PopupMenu.SignalName.IdPressed,Callable.From<long>(id=>AddBeat((StoryBeat.BeatKind)id)));
        _menusReady=true;UpdateMenuStates();
    }
    internal void RunMenuAction(MenuAction action){
        if(_menuEntries.TryGetValue(action,out var item)&&item.Enabled())item.Run();UpdateMenuStates();
    }
    void UpdateMenuStates(){
        if(!_menusReady)return;
        foreach(var item in _menuEntries.Values)item.Menu.SetItemDisabled(item.Index,!item.Enabled());
        void Check(MenuAction id,bool value){var item=_menuEntries[id];item.Menu.SetItemChecked(item.Index,value);}
        Check(MenuAction.CurrentScene,!_libraryMode);Check(MenuAction.Library,_libraryMode);Check(MenuAction.Rehearsal,_previewPanel.Visible);
        Check(MenuAction.Curved,_canvas.Wires==StoryCanvas.WireKind.Curved);Check(MenuAction.Elbow,_canvas.Wires==StoryCanvas.WireKind.Elbow);Check(MenuAction.Straight,_canvas.Wires==StoryCanvas.WireKind.Straight);
        var undo=_menuEntries[MenuAction.Undo];undo.Menu.SetItemText(undo.Index,CanUndo?"Undo "+UndoLabel:"Undo");
        var redo=_menuEntries[MenuAction.Redo];redo.Menu.SetItemText(redo.Index,CanRedo?"Redo "+RedoLabel:"Redo");
        _addMenu.Disabled=Graph==null;
    }
    bool CanLocateCaller()=>_browserReady&&!_libraryMode&&CurrentInvocation?.Source is {} source&&GodotObject.IsInstanceValid(source);
    void LocateCaller(){if(CanLocateCaller())LocateSource?.Invoke(CurrentInvocation!.Source!);}
    void RefreshBrowser(){InvalidateLibrary();RequestCurrentScene?.Invoke();RefreshSceneContext();}
}
