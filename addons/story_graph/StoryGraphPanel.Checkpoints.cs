using Godot;
using System;
using System.Text.Json;
namespace StoryGraphKit.Editor;
public partial class StoryGraphPanel
{
    string _rehearsalId=Guid.NewGuid().ToString("N");
    public sealed class RehearsalCheckpoint {public string Execution {get;set;}="";public StoryExecutionCheckpoint Interpreter {get;set;}=new();}
    public string ExportRehearsalCheckpoint(){if(_execution==null||Graph==null)throw new InvalidOperationException("Start rehearsal before exporting a checkpoint.");return JsonSerializer.Serialize(new RehearsalCheckpoint{Execution=_rehearsalId,Interpreter=_execution.CaptureCheckpoint(StoryHostIntegration.Current.CreateRehearsalBindings(Graph))},new JsonSerializerOptions{WriteIndented=true});}
    public void RestoreRehearsalCheckpoint(string json){
        if(Graph==null)throw new InvalidOperationException("Open the matching parent graph before restore.");
        var checkpoint=JsonSerializer.Deserialize<RehearsalCheckpoint>(json)??throw new InvalidOperationException("Empty rehearsal checkpoint.");
        var execution=new StoryExecution(Graph,StoryHostIntegration.Current.CreateRehearsalEffects(),pauseAtConditions:true,inputs:PreviewArguments());
        execution.RestoreCheckpoint(checkpoint.Interpreter,StoryHostIntegration.Current.CreateRehearsalBindings(Graph));
        _execution=execution;_rehearsalId=checkpoint.Execution;RefreshPreview();
    }
    void InitializeCheckpointControls(){
        var controls=GetNode(Preview+"Controls");
        var export=controls.GetNodeOrNull<Button>("RehearsalExport");if(export==null){export=new Button{Name="RehearsalExport",Text="Export…",TooltipText="Export rehearsal checkpoint"};controls.AddChild(export);}
        var restore=controls.GetNodeOrNull<Button>("RehearsalRestore");if(restore==null){restore=new Button{Name="RehearsalRestore",Text="Restore…",TooltipText="Restore rehearsal checkpoint"};controls.AddChild(restore);}
        var save=GetNodeOrNull<FileDialog>("RehearsalSave");if(save==null){save=new FileDialog{Name="RehearsalSave",FileMode=FileDialog.FileModeEnum.SaveFile,Access=FileDialog.AccessEnum.Filesystem,Filters=new[]{"*.json ; Rehearsal checkpoint"},Title="Export sandbox checkpoint"};AddChild(save);}
        var load=GetNodeOrNull<FileDialog>("RehearsalLoad");if(load==null){load=new FileDialog{Name="RehearsalLoad",FileMode=FileDialog.FileModeEnum.OpenFile,Access=FileDialog.AccessEnum.Filesystem,Filters=new[]{"*.json ; Rehearsal checkpoint"},Title="Restore sandbox checkpoint"};AddChild(load);}
        Bind(export,BaseButton.SignalName.Pressed,Callable.From(()=>save.PopupCenteredRatio(.6f)));Bind(restore,BaseButton.SignalName.Pressed,Callable.From(()=>load.PopupCenteredRatio(.6f)));
        Bind(save,FileDialog.SignalName.FileSelected,Callable.From<string>(path=>{try{using var file=FileAccess.Open(path,FileAccess.ModeFlags.Write)??throw new InvalidOperationException("Cannot write checkpoint.");file.StoreString(ExportRehearsalCheckpoint());Status("Exported simulated rehearsal checkpoint");}catch(Exception e){Status(e.Message);}}));
        Bind(load,FileDialog.SignalName.FileSelected,Callable.From<string>(path=>{try{using var file=FileAccess.Open(path,FileAccess.ModeFlags.Read)??throw new InvalidOperationException("Cannot read checkpoint.");RestoreRehearsalCheckpoint(file.GetAsText());Status("Restored simulated rehearsal checkpoint");}catch(Exception e){Status(e.Message);}}));
    }
}
