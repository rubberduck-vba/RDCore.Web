# 6.0 Machines

A machine is one runtime session of the application's program, and it runs one procedure at a time. Each machine has a state of its own: module-level
variables, `Static` locals, objects, open files, error state and current directory. Each request runs on a machine it has alone until its answer, so two
requests never share that state, and a procedure needs no locks. Requests run at the same time on several machines.

The endpoints of a controller with `'@KeptMachine` run on kept machines instead ([§6.2](#62-kept-machines)): each key has a machine of its own, and its
requests share that machine's state, one request at a time.

The procedure of a class module runs on a new instance of the class, made for its request as `New` makes one: `Class_Initialize` runs before the
procedure, and `Class_Terminate` once the procedure returns and its value is converted to JSON. An unhandled error or an `End` ends the run, and the
run's end lets go of the instance. An error that `Class_Initialize` does not handle is the request's run-time error
([§5.2](rdweb.5.0.responses.md#52-run-time-errors)), and the procedure does not run. The procedure of a class whose `VB_PredeclaredId` is `True` runs on the
object its factory returns instead ([§2.8](rdweb.2.0.annotations.md#28-controllerfactory)), and its default instance runs only the factory. State that
outlives a request lives in a standard module, or in a `Singleton` service ([§7.3](rdweb.7.0.hosting.md#73-the-request-dispatch)), on a kept machine.

---
## 6.1 The Machine Pool

### Static Semantics

The pool's size and limits are its options. A pool whose options are out of range is not started: `StartAsync` throws an `ArgumentOutOfRangeException`.

|Option|Default|Valid values|Meaning|
|---|---|---|---|
|`MinMachines`|`1`|From `0` to `MaxMachines`.|The machines the pool makes when it starts, and keeps once it has made them.|
|`MaxMachines`|The processor count.|`1` or more.|The machines the pool holds at most.|
|`RecycleAfter`|`1000`|`1` or more.|The requests a machine serves before the pool disposes it and makes another.|
|`RequestTimeout`|90 seconds|Positive, and at most 49 days with `StopTimeout`.|How long a request may take, from its arrival to its answer, its wait for a machine included. A run of the [exception handler](rdweb.7.0.hosting.md#errors-of-every-controller) after it has the same limit of its own, from its start.|
|`StopTimeout`|5 seconds|Positive, and at most 49 days with the timeout it follows.|How long a machine has to stop, past the deadline of its request or of its reset, before the pool abandons it.|
|`ResetTimeout`|5 seconds|Positive, and at most 49 days with `StopTimeout`.|How long a machine's reset may take.|

### Runtime Semantics

|When|The pool|
|---|---|
|It starts|Makes `MinMachines` machines, all idle.|
|A request arrives and a machine is idle|Runs the procedure on that machine.|
|No machine is idle, and the pool holds fewer than `MaxMachines`|Makes a machine for the request.|
|No machine is idle, and the pool holds `MaxMachines`|The request waits for a machine, without holding a thread. A pool of one machine serves its requests one at a time.|
|A machine cannot be made|A machine that is lost and cannot be replaced leaves its place to the first request that waits, which tries to make one. A request that cannot make a machine waits again, at the end of the line, while the pool holds another machine, and that machine serves it; it fails with the error only when the pool holds none, and leaves its place to the request that waits next, so that requests that wait fail in the order they arrived. The pool grows back by itself: the next request that finds no machine idle makes one.|
|The client aborts a request while it waits|The request does not run, and the machine serves the next one.|
|The procedure completed, raised a run-time error, ran an `End` statement, or was not found|Resets the machine, then makes it idle.|
|The procedure ended any other way, or the machine failed|Recycles the machine: disposes it, and makes another.|
|The machine has served `RecycleAfter` requests|Recycles the machine.|
|A reset fails, or does not complete within `ResetTimeout`|Recycles the machine.|
|It is disposed|Takes no more requests. It ends each idle machine at once, all together, and each other machine when its request ends, and waits for the machines it is making, resetting or disposing.|

A reset returns the machine to the state it was made in. It releases the module-level variables and `Static` locals, running the `Class_Terminate` of each
object it releases, closes the open files, clears the error state and restores the current directory. Nothing of one request reaches the next.

The [exception handler](rdweb.7.0.hosting.md#errors-of-every-controller) runs on a machine of the pool, in a run with its own deadline, for a controller with `'@KeptMachine` too.

### Deadlines

Each deadline runs from the request's arrival, from the start of the exception handler's run, or from the start of a reset.

|Deadline|Passed while|Then|
|---|---|---|
|`RequestTimeout`|The request waits for a machine|The request is refused and never runs: `503 Service Unavailable` ([§5.3](rdweb.5.0.responses.md#53-other-outcomes)).|
|`RequestTimeout`|The procedure runs|The procedure is interrupted between two instructions, and the machine is recycled.|
|`RequestTimeout` and `StopTimeout`|The machine has not stopped|The pool abandons the machine and makes another. The request answers `500` as interrupted ([§5.3](rdweb.5.0.responses.md#53-other-outcomes)). The pool disposes the abandoned machine if it ever ends.|
|`ResetTimeout`|The reset runs|The reset is cut short, and the machine is recycled. A machine that has not stopped `StopTimeout` later is abandoned.|

A machine sees an interruption only once a call outside the program, to a `Declare` procedure or a COM object, returns. A machine that waits on one past its
deadlines is abandoned.

---
## 6.2 Kept Machines

A controller with `'@KeptMachine` ([§2.5](rdweb.2.0.annotations.md#25-keptmachine)) keeps a machine for each value of its key's route parameter. A request
runs on its key's machine, which is never reset: its module-level variables, its objects and the rest of its state are what the key's earlier requests left.
A game, a wizard or any other conversation of several requests keeps its state in a standard module.

Each request's `RequestContext`, and so its `User`, is its own caller's and goes when the request ends
([§7.3](rdweb.7.0.hosting.md#73-the-request-dispatch)). What the program's code stores of a user stays for the next caller of that key. `'@Authorize`
([§2.9](rdweb.2.0.annotations.md#29-authorize-and-allowanonymous)) decides who may call the controller. It does not decide whose kept program a caller
reaches: any signed-in user who meets its policies and knows or guesses a key reaches that key's machine.

### Static Semantics

The registry's limits are its options. A registry whose options are out of range is not made: its constructor throws an `ArgumentOutOfRangeException`.

|Option|Default|Valid values|Meaning|
|---|---|---|---|
|`MaxMachines`|`100`|`1` or more.|The machines kept at most.|
|`IdleTimeout`|20 minutes|Positive, and at most 49 days.|How long a machine is kept without a request.|
|`RequestTimeout`|90 seconds|Positive, and at most 49 days with `StopTimeout`.|How long a request may take, from its arrival to its answer, its wait for its machine included. A run of the [exception handler](rdweb.7.0.hosting.md#errors-of-every-controller) after it has the pool's `RequestTimeout` ([§6.1](#61-the-machine-pool)), from its start.|
|`StopTimeout`|5 seconds|Positive, and at most 49 days with the timeout it follows.|How long a machine has to stop, past the deadline of its request or of its reset, before it is abandoned.|
|`ResetTimeout`|5 seconds|Positive, and at most 49 days with `StopTimeout`.|How long the reset that ends a machine may take.|

An application that maps the endpoints of such a controller gives `MapRDWebEndpoints` a registry. Mapping them without one throws an `ArgumentException`.

### Runtime Semantics

A request with several query string values that [§4.4](rdweb.4.0.binding.md#44-values-that-do-not-convert) refuses reaches none of these rows.

|When|The registry|Response|
|---|---|---|
|A request to a `'@NewMachine` endpoint, and its key has no machine|Makes the machine, then runs the procedure on it.|As [§5.0](rdweb.5.0.responses.md) describes.|
|The same, and its key has a machine|Runs nothing.|`409 Conflict`, with problem details.|
|The same, and `MaxMachines` machines are kept|Runs nothing, and keeps every machine.|`503 Service Unavailable`, with problem details and a `Retry-After` of one second.|
|A request to another endpoint, and its key has no machine|Runs nothing.|`404 Not Found`, with problem details.|
|A request to another endpoint, and its key has a machine|Runs the procedure on it once it is free: one request at a time, in the order they arrive. A request waits without holding a thread.|As [§5.0](rdweb.5.0.responses.md) describes.|
|A request to a `'@NewMachine` endpoint has a value that is missing or does not convert ([§4.4](rdweb.4.0.binding.md#44-values-that-do-not-convert)).|Disposes the machine it made: its key has none, and the request can be sent again.|`400`, as [§4.4](rdweb.4.0.binding.md#44-values-that-do-not-convert) describes.|
|Otherwise, the procedure completed, was not found, or the request had a run-time error that ends nothing, such as an argument that does not convert or is missing, or an error that `Class_Initialize` leaves unhandled as the request's objects are made|Keeps the machine.|As [§5.0](rdweb.5.0.responses.md) describes.|
|The procedure ran an `End` statement|Disposes the machine: its key has none afterwards.|`204 No Content`.|
|A run-time error that nothing handles ended the program|Disposes the machine: its key has none afterwards, and a `'@NewMachine` request makes a new one.|`500`, as [§5.2](rdweb.5.0.responses.md#52-run-time-errors) describes, or what the [exception handler](rdweb.7.0.hosting.md#errors-of-every-controller) returns; the key's next request, `404 Not Found`.|
|The procedure ended any other way, or the machine failed|Disposes the machine.|As [§5.3](rdweb.5.0.responses.md#53-other-outcomes) describes.|
|A request waits for a machine that is then disposed|Runs nothing.|`404 Not Found`.|
|A machine has had no request for `IdleTimeout`|Disposes it. A request that holds its machine stops its idle time, and its answer starts it again.|None.|
|It is disposed|Takes no more requests. It disposes each free machine at once, and each other machine when its request ends.|None.|

A machine ends by a reset with a deadline, then it is disposed: the reset lets go of the objects its module-level variables hold, and their `Class_Terminate` runs. One that has not ended within `ResetTimeout` is cut short, and a machine that has not stopped `StopTimeout` later is abandoned and disposed if it ever ends. An `End` statement, or a run-time error
that nothing handles, ends the program instead: it lets go of everything the program holds in memory (module-level variables, `Static` locals and objects),
and no `Class_Terminate` runs. What the program saved elsewhere stays. The machine is then disposed, and its key has none. A program that must outlive its
errors handles them, with `On Error` or an `IErrorHook` that returns a result ([§7.3](rdweb.7.0.hosting.md#73-the-request-dispatch)). The [exception handler](rdweb.7.0.hosting.md#errors-of-every-controller) runs after
the program ended: the result it returns is the response, and the program stays ended.

The deadlines are those of the pool ([§6.1](#deadlines)), without a reset: a request that waits for its machine past `RequestTimeout` is refused and never
runs, one that runs past it is interrupted and its machine disposed, and a machine that has not stopped `StopTimeout` later is abandoned. A client that
aborts a request while it waits leaves the machine to the next one.

---
## 6.3 Metrics

The RDCore.Web host publishes four .NET metrics on the meter `RDCore.Web` when it serves a composition. `dotnet-counters` reads them from the running host,
for example `dotnet-counters monitor --process-id <id> --counters RDCore.Web`.

|Instrument|Kind|Reads|
|---|---|---|
|`rdcore.web.pool.machines`|Observable gauge|The machines the pool holds: idle, serving a request, or being made. An abandoned machine is not one of them.|
|`rdcore.web.kept.machines`|Observable gauge|The kept machines: made, or being made.|
|`rdcore.web.pool.abandoned`|Observable counter|The pool's machines abandoned because they did not stop past the deadline of their request, or of the reset that follows it.|
|`rdcore.web.pool.failed`|Observable counter|The times the pool, once started, could not make a machine, whether a request waited for it or not.|

`rdcore.web.pool.abandoned` does not count a machine that does not stop while it is being ended (recycled, or disposed with the pool), and no instrument
counts the kept machines that are abandoned. `rdcore.web.pool.failed` does not count a making whose request was aborted or passed its deadline before the
making failed, or a kept machine that cannot be made: its request gets the error.

Once started, when the pool cannot make a machine and no request gets that failure as its error, the pool also logs an error, with the exception: the failed
machine was replacing one the pool let go, or its request waits for another machine.

---
## Implementation

|Type or member|Role|
|---|---|
|[`RDWebMachinePool`](xref:RDCore.Web.Machines.RDWebMachinePool)|The pool: borrows a machine for each request, returns, resets, recycles and abandons them.|
|[`RDWebMachinePoolOptions`](xref:RDCore.Web.Machines.RDWebMachinePoolOptions)|The pool's size and limits.|
|[`RDWebKeptMachines`](xref:RDCore.Web.Machines.RDWebKeptMachines)|The kept machines: makes a machine for a key, runs each request of the key on it, and disposes it.|
|[`RDWebKeptMachinesOptions`](xref:RDCore.Web.Machines.RDWebKeptMachinesOptions)|The registry's limits.|
|[`RDWebKeptMachineAnswer`](xref:RDCore.Web.Machines.RDWebKeptMachineAnswer)|What a request to a kept machine reached: what the machine answered, or why it reached none.|
|[`IComposedProgram`](xref:RDCore.SDK.Runtime.Hosting.IComposedProgram)|The program the pool makes its machines from.|
|[`IProgramMachine`](xref:RDCore.SDK.Runtime.Hosting.IProgramMachine)|A machine: it runs a procedure, and resets.|

---
## Tests

|Rule|Test|
|---|---|
|A pool of one machine runs a second request once the first has returned|`RDWebMachinePoolTests.APoolOfOneMachine_RunsASecondRequestOnlyOnceTheFirstHasReturned`|
|Two machines run two requests at once|`RDWebMachinePoolTests.APoolOfTwoMachines_RunsTwoRequestsAtOnce_EachOnAMachineOfItsOwn`|
|The pool makes a machine for a request that finds none idle, up to its maximum|`RDWebMachinePoolTests.ThePool_MakesAMachineForARequestThatFindsNoneIdle_UpToItsMaximum`|
|A request that waits makes a machine when the one it waits for goes, or is not made|`RDWebMachinePoolTests.ARequestThatWaits_MakesAMachine_WhenTheOneItWaitsForGoesAndCannotBeReplaced`, `RDWebMachinePoolTests.ARequestThatWaits_MakesAMachine_WhenTheRequestThatWasMakingOneIsCancelled`, `RDWebMachinePoolTests.ARequestCancelledAsItIsHandedAPlace_MakesNoMachine_AndTheNextThatWaitsMakesOne`|
|A request answers before its replacement machine is made, and one that cannot make a machine waits again for another|`RDWebMachinePoolTests.ARequestWhoseMachineGoes_IsAnsweredBeforeItsReplacementIsMade`, `RDWebMachinePoolTests.RequestsThatWait_AreServedByAMachineThatStillRuns_WhenNoOtherCanBeMade`, `RDWebMachinePoolTests.APoolThatLostAMachine_MakesOneAgain_ForTheNextRequestThatFindsNoneIdle`, `RDWebMachinePoolTests.ARequestThatWaitsAgain_IsRefused_WhenItsDeadlinePasses`, `RDWebMachinePoolTests.ARequestThatWaitsAgain_IsRefusedAsDisposed_WhenThePoolIsDisposed`, `RDWebMachinePoolTests.RequestsThatWait_FailInTheOrderTheyArrived_WhenNoMachineIsLeft_AndNoneCanBeMade`|
|Requests that wait are served in the order they arrived|`RDWebMachinePoolTests.RequestsThatWait_AreServedInTheOrderTheyArrived_WhenAMachineGoesAndCannotBeReplaced`|
|An aborted request that waits does not run|`RDWebMachinePoolTests.ARequestCancelledWhileItWaits_DoesNotRun_AndTheMachineServesTheNextOne`|
|A machine is reset after each request|`RDWebMachinePoolTests.AfterEachRequest_TheMachineIsReset_BeforeItServesTheNextOne`|
|Completed, a run-time error, `End` and not found keep the machine|`RDWebMachinePoolTests.AMachineWhoseRequestEndedNormally_IsResetAndServesTheNextOne`|
|Any other outcome recycles the machine|`RDWebMachinePoolTests.AMachineWhoseRequestDidNotEnd_IsRecycled_AndAnotherServesTheNextOne`|
|A machine that fails is recycled|`RDWebMachinePoolTests.AMachineWhoseInvocationThrows_IsRecycled_AndAnotherServesTheNextOne`|
|A machine is recycled after `RecycleAfter` requests|`RDWebMachinePoolTests.AMachine_IsRecycledOnceItHasServedRecycleAfterRequests`|
|A reset that fails or does not complete recycles the machine|`RDWebMachinePoolTests.AMachineWhoseResetDoesNotComplete_IsRecycled`|
|A reset past its deadline is cut short, and a machine that does not stop is abandoned|`RDWebMachinePoolTests.AResetPastItsDeadline_IsCancelled_AndAMachineThatThenDoesNotStop_IsAbandonedAndReplaced`|
|A request past its deadline is interrupted, and its machine recycled|`RDWebMachinePoolTests.ARequestPastItsDeadline_IsCancelled_AndItsMachineRecycled`|
|A machine that does not stop is abandoned, and the request answers interrupted|`RDWebMachinePoolTests.ARequestWhoseMachineDoesNotStopAfterItsDeadline_AnswersInterrupted_AndItsMachineIsAbandonedAndReplaced`|
|A request that waits past its deadline is refused|`RDWebMachinePoolTests.ARequestThatWaitsForAMachinePastItsDeadline_IsRefused_AndNeverRuns`|
|Disposing the pool disposes its machines, and waits for the ones it is making, resetting or disposing|`RDWebMachinePoolTests.DisposingThePool_DisposesItsIdleMachines_AndOneServingARequestOnceItEnds`, `RDWebMachinePoolTests.DisposingThePool_DisposesEveryIdleMachine_WhenOneFailsAsItIsDisposed`, `RDWebMachinePoolTests.DisposingThePool_WaitsForTheMachineItIsMaking`, `RDWebMachinePoolTests.DisposingThePool_WaitsForAMachineThatIsReturned`|
|A pool of an invalid size is not started|`RDWebMachinePoolTests.APoolOfAnInvalidSize_IsRefused`|
|A pool with a limit that is out of range is not started|`RDWebMachinePoolTests.APoolWithALimitThatIsOutOfRange_IsRefused`|
|A key's requests run on the machine its first made, never reset; two keys have two machines|`RDWebKeptMachinesTests.ARequestThatMakesAMachine_RunsOnIt_AndEveryLaterRequestOfItsKeyRunsOnTheSameMachine_NeverReset`, `RDWebKeptMachinesTests.TwoKeys_EachHaveAMachineOfTheirOwn`, `RDWebKeptMachinesHostingTests.ARequestThatMakesItsKeysMachine_RunsOnIt_AndTheKeysLaterRequestsRunOnTheSameMachine`|
|A key with no machine, or one that has one already, runs nothing|`RDWebKeptMachinesTests.ARequestForAKeyWithNoMachine_ReachesNone`, `RDWebKeptMachinesTests.ARequestThatMakesAMachineForAKeyThatHasOne_IsNotRun`, `RDWebKeptMachinesHostingTests.ARequestOfAKeyWithNoMachine_AnswersNotFound_AndMakesNone`, `RDWebKeptMachinesHostingTests.ARequestThatMakesAMachineForAKeyThatHasOne_AnswersConflict_AndRunsNothing`|
|A machine more than `MaxMachines` is refused, and no machine is evicted|`RDWebKeptMachinesTests.ARequestThatWouldMakeOneMachineMoreThanTheMaximum_IsRefused_AndTheKeptMachinesStay`, `RDWebKeptMachinesHostingTests.ARequestThatWouldMakeOneMachineMoreThanTheMaximum_AnswersServiceUnavailable_WithWhenToRetry`|
|A key's requests run one at a time, in the order they arrive|`RDWebKeptMachinesTests.TwoRequestsOfOneKey_RunOneAtATime_InTheOrderTheyArrive`, `RDWebKeptMachinesTests.ARequestOfAKeyWhoseMachineIsBeingMade_WaitsForIt_AndRunsOnIt`|
|A refused argument of the request that made a machine leaves none for its key; on a machine made before, it keeps it|`RDWebKeptMachinesTests.AnArgumentRefusedToTheRequestThatMakesAMachine_LeavesNoMachine_AndItsKeyCanMakeAnother`, `RDWebKeptMachinesTests.AnArgumentRefusedOnAMachineMadeBefore_KeepsTheMachine`, `RDWebKeptMachinesHostingTests.ARefusedArgumentOfTheRequestThatMakesAMachine_AnswersBadRequest_AndTheRequestCanBeSentAgain`|
|Completed, not found and a run-time error that ends nothing keep the machine; anything else disposes it|`RDWebKeptMachinesTests.AMachineWhoseRequestEndedAsARunEnds_IsKept`, `RDWebKeptMachinesTests.AMachineWhoseRequestEndedAnyOtherWay_IsDisposed_AndItsKeyHasNoMachine`, `RDWebKeptMachinesTests.AMachineWhoseInvocationThrows_IsDisposed_AndItsKeyHasNoMachine`, `RDWebKeptMachinesTests.AMachineThatCannotBeMade_LeavesItsKeyFree`|
|A run-time error that nothing handles disposes the machine and answers `500`, and the key can be made again; a refused argument keeps the program|`RDWebKeptMachinesTests.AMachineWhoseProgramAnErrorEnded_IsDisposed_AndItsKeyCanMakeAnother`, `RDWebKeptMachinesHostingTests.AnErrorThatEndsAKeptProgram_AnswersInternalServerError_ThenNotFound_AndTheKeyCanBeMadeAgain`, `RDWebKeptProgramIntegrationTests.AnErrorNothingHandlesEndsTheProgram_AndARefusedArgumentKeepsIt`|
|A runtime that does not say whether an error ended the program leaves the machine kept, with one warning|`RDWebKeptMachinesTests.AMachineThatDoesNotSayWhetherItsProgramEnded_IsKept_AndTheLogSaysSoOnce`|
|A request of a kept program is given its own caller's user, after a request that completed and after one that failed|`RDWebKeptProgramIntegrationTests.ARequestOfAKeptProgram_IsGivenItsOwnCallersUser`|
|`End` disposes the machine and answers `204`|`RDWebKeptMachinesHostingTests.AProcedureThatEndsItsMachine_AnswersNoContent_AndItsKeyHasNoMachineAfterwards`|
|A request that waits for a machine then disposed reaches none|`RDWebKeptMachinesTests.ARequestThatWaitsForAMachineThatThenEnds_ReachesNone`|
|A machine idle for `IdleTimeout` is disposed; a busy one is not idle|`RDWebKeptMachinesTests.AMachineWithNoRequestForItsIdleTimeout_IsDisposed_AndEachRequestRestartsTheTimeout`, `RDWebKeptMachinesTests.AnIdleTimeoutThatPassedBeforeARequest_DoesNotEndTheMachine_WhenItIsHandledAfterIt`, `RDWebKeptMachinesTests.AMachineServingARequest_IsNotIdle`|
|The deadlines and an aborted wait|`RDWebKeptMachinesTests.ARequestThatWaitsForItsMachinePastItsDeadline_IsRefused_AndNeverRuns`, `RDWebKeptMachinesTests.ARequestCancelledWhileItWaits_DoesNotRun`, `RDWebKeptMachinesTests.ARequestWhoseMachineDoesNotStopAfterItsDeadline_AnswersInterrupted_AndItsMachineIsDisposedOnceItEnds`|
|Disposing the registry disposes its machines, an abandoned one once it ends|`RDWebKeptMachinesTests.DisposingTheRegistry_DisposesAFreeMachineNow_AndABusyOneOnceItsRequestEnds`, `RDWebKeptMachinesTests.AMachineAbandonedOnceTheRegistryIsDisposed_IsDisposedOnlyOnceItEnds`, `RDWebKeptMachinesTests.DisposingTheRegistry_WaitsForAMachineItIsDisposing`|
|A machine ends by a reset with a deadline, then it is disposed; one that ignores its token is abandoned|`RDWebMachinePoolTests.AMachineThePoolRecycles_IsEndedByAResetWithADeadline_AndDisposedOnceItIsCut`, `RDWebMachinePoolTests.DisposingThePool_EndsAnIdleMachineByAResetWithADeadline`, `RDWebMachinePoolTests.DisposingThePool_EndsItsIdleMachinesTogether_InOneDeadline`, `RDWebMachinePoolTests.AMachineWhoseEndingIgnoresItsToken_IsAbandonedAtTheDeadlines_AndDisposedOnceItEnds`, `RDWebMachinePoolTests.DisposingThePool_DisposesAMachineWhoseResetFailsOrAnswersFalse`, `RDWebKeptMachinesTests.AMachineIdlePastItsIdleTimeout_IsEndedByAResetWithADeadline_AndDisposedOnceItIsCut`, `RDWebKeptMachinesTests.AMachineWhoseRequestEndsIt_IsEndedByAResetWithADeadline`, `RDWebKeptMachinesTests.DisposingTheRegistry_EndsEachFreeMachineByAResetWithADeadline_AllTogether`, `RDWebKeptMachinesTests.AMachineWhoseResetFailsOrAnswersFalseAsItEnds_IsDisposed`|
|The host's metrics read the pool's and the registry's machines, and each counter its own number|`RDWebMetricsTests.TheHost_ReportsItsPoolsMachinesAndItsKeptMachines_OnAMeterOfItsOwn`, `RDWebMetricsTests.EachCounter_ReadsItsOwnNumber_AlsoOnceThePoolAndTheKeptMachinesAreDisposed`|
|A machine that cannot be made is counted once, and a canceled making is not|`RDWebMetricsTests.AReplacementThatCannotBeMade_IsCountedOnce_AndLoggedOnce`, `RDWebMetricsTests.AMachineARequestCannotMake_IsCountedOnce_AndLoggedOnlyWhenTheRequestDoesNotGetIt`, `RDWebMetricsTests.AMakingCancelledWithItsRequest_IsNotCounted`|
|The host logs a machine that cannot be made and that no request waits for|`RDWebMetricsTests.TheHost_LogsAndCountsAMachineItCouldNotMake_ThatNoRequestWaitedFor`|
|A registry with a limit that is out of range is not made|`RDWebKeptMachinesTests.ARegistryWithALimitThatIsOutOfRange_IsRefused`|
|Endpoints that keep machines need a registry|`RDWebKeptMachinesHostingTests.EndpointsThatKeepMachines_MappedWithNoKeptMachines_AreAnArgumentException`|
