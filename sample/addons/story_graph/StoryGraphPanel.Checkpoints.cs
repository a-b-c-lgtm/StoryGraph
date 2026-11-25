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
        var export=new Button{Text="Export…",TooltipText="Export rehearsal checkpoint"};var restore=new Button{Text="Restore…",TooltipText="Restore rehearsal checkpoint"};GetNode(Preview+"Controls").AddChild(export);GetNode(Preview+"Controls").AddChild(restore);
        var save=new FileDialog{FileMode=FileDialog.FileModeEnum.SaveFile,Access=FileDialog.AccessEnum.Filesystem,Filters=new[]{"*.json ; Rehearsal checkpoint"},Title="Export sandbox checkpoint"};AddChild(save);
        var load=new FileDialog{FileMode=FileDialog.FileModeEnum.OpenFile,Access=FileDialog.AccessEnum.Filesystem,Filters=new[]{"*.json ; Rehearsal checkpoint"},Title="Restore sandbox checkpoint"};AddChild(load);
        export.Pressed+=()=>save.PopupCenteredRatio(.6f);restore.Pressed+=()=>load.PopupCenteredRatio(.6f);
        save.FileSelected+=path=>{try{using var file=FileAccess.Open(path,FileAccess.ModeFlags.Write)??throw new InvalidOperationException("Cannot write checkpoint.");file.StoreString(ExportRehearsalCheckpoint());Status("Exported simulated rehearsal checkpoint");}catch(Exception e){Status(e.Message);}};
        load.FileSelected+=path=>{try{using var file=FileAccess.Open(path,FileAccess.ModeFlags.Read)??throw new InvalidOperationException("Cannot read checkpoint.");RestoreRehearsalCheckpoint(file.GetAsText());Status("Restored simulated rehearsal checkpoint");}catch(Exception e){Status(e.Message);}};
    }
}
