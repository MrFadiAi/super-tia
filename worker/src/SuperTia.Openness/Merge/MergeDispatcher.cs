using SuperTia.Contracts;
using SuperTia.Merge.Service;

namespace SuperTia.Openness.Merge;

/// <summary>
/// The one entrance of the roll-out engine (TiaMerge inside Super Tia): takes the <c>merge</c> worker
/// request and routes <see cref="WorkerRequest.MergeAction"/> with <see cref="WorkerRequest.MergeArgs"/>
/// (<see cref="MergeService"/>). A short action is answered here and now; a long one (reading, copying, undoing,
/// a command) gets a job id at once and job.status gives its lines and result. The actions are listed in
/// worker/docs/merge-actions.md.
/// </summary>
public static class MergeDispatcher
{
    public static WorkerResponse Dispatch(WorkerRequest request)
    {
        try
        {
            var reply = MergeService.Current.Router.Dispatch(request.MergeAction, request.MergeArgs);
            return reply.Success
                ? new WorkerResponse { Success = true, Payload = reply.Payload ?? "{}" }
                : new WorkerResponse { Success = false, Error = reply.Error };
        }
        catch (Exception ex)
        {
            // The engine never ends the worker: a fault of the dispatcher itself becomes the error of this request.
            // The whole exception goes to the worker's error output: where it came from matters when it is a fault of the program.
            Console.Error.WriteLine("[MERGE] " + ex);
            return new WorkerResponse { Success = false, Error = "The roll-out action failed: " + MergeRouter.Describe(ex) };
        }
    }
}
