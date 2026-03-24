Imports System
Imports System.Reflection

' ============================================================
'  Main.vb — Entry point for the VbValidation project.
'  Only the things called from here (directly or transitively)
'  should be LIVE.  Everything else is intentional dead code.
' ============================================================

Module Program

    Sub Main()

        ' ── Scenario 3: interface dispatch ───────────────────────────────
        ' FriendlyGreeter.Greet() must be LIVE (called via IGreeter interface).
        ' FriendlyGreeter.Farewell() must be DEAD (never called).
        Dim greeter As IGreeter = New FriendlyGreeter()
        greeter.Greet("World")

        ' ── Scenario 4: fields ───────────────────────────────────────────
        ' FieldScenarios._status  → write-only (assigned, never read) = DEAD
        ' FieldScenarios._stale   → fully dead (never touched)        = DEAD
        ' FieldScenarios._name    → live (written + read)             = LIVE
        Dim fs As New FieldScenarios()
        fs.SetStatus("active")
        Console.WriteLine(fs.GetName())

        ' ── Scenario 5: unused parameter ─────────────────────────────────
        ' unusedFlag is never referenced inside ProcessItem → DEAD parameter
        ProcessItem(1, False)

        ' ── Scenario 6: dead local variable ──────────────────────────────
        ComputeValue()

        ' ── Scenario 7: targeted reflection (Fix 1 demo) ─────────────────
        ' "SecretOperation" passed to GetMethod() → protected (LIVE)
        ' "Description" in the UI label below is NOT a GetMethod call →
        '   the method Description() remains DEAD despite the string match.
        ' System.Reflection import is LIVE — MethodInfo used by name
        Dim mi As MethodInfo = GetType(ReflectionTarget).GetMethod("SecretOperation")
        mi?.Invoke(New ReflectionTarget(), Nothing)


        Dim uiLabel As String = "Please enter a Description for the item"
        Console.WriteLine(uiLabel)

        ' ── Scenario 8: CallByName reflection ────────────────────────────
        ' "PerformAction" is the 2nd arg to CallByName → protected (LIVE)
        ' InactiveAction() is never called → DEAD
        Dim lbt As New LateBindTarget()
        CallByName(lbt, "PerformAction", CallType.Method)

        ' ── Scenario 9: dead enum member ─────────────────────────────────
        ' OrderStatus.Cancelled is never referenced → DEAD
        Dim s1 = OrderStatus.Active
        Dim s2 = OrderStatus.Pending
        Console.WriteLine($"{s1}, {s2}")

        ' ── Scenario 10: dead constant ───────────────────────────────────
        ' AppConstants.Timeout is never used → DEAD
        Console.WriteLine(AppConstants.MaxItems)

        ' ── Scenario 11: dead event ──────────────────────────────────────
        ' EventSource.ConnectionLost is never raised or handled → DEAD
        Dim es As New EventSource()
        AddHandler es.DataReceived, AddressOf HandleData
        es.OnDataReceived()

    End Sub

    ' Handler is live (wired via AddHandler above)
    Private Sub HandleData()
        Console.WriteLine("Data received")
    End Sub

End Module
