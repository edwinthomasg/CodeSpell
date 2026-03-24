Imports System
Imports System.Text           ' EXPECT dead Import  — StringBuilder never used in this file
Imports System.Collections    ' EXPECT dead Import  — no collections used in this file
Imports System.Reflection     ' LIVE               — used by ReflectionTarget scenario

' ============================================================
'  Scenarios.vb — Intentional dead-code scenarios.
'
'  Each scenario is annotated:
'    EXPECT DEAD   → analyzer SHOULD flag this
'    EXPECT LIVE   → analyzer must NOT flag this
' ============================================================

' ── Scenario 1: Dead method ──────────────────────────────────────────────────
' A plain method that is never called from anywhere.
'
' EXPECT DEAD  Method  NeverCalledMethod
Public Module ScenarioOne

    Public Sub NeverCalledMethod()
        Console.WriteLine("I am never called")
    End Sub

End Module

' ── Scenario 2: Dead class ───────────────────────────────────────────────────
' An entire class that is never instantiated or referenced.
'
' EXPECT DEAD  Class   OrphanClass
' EXPECT DEAD  Method  OrphanClass.DoWork
Class OrphanClass

    Public Sub DoWork()
        Console.WriteLine("Dead class body")
    End Sub

End Class

' ── Scenario 3: Interface dispatch ───────────────────────────────────────────
' FriendlyGreeter.Greet  is called via IGreeter in Main → LIVE
' FriendlyGreeter.Farewell is never called              → DEAD
'
' EXPECT LIVE   Interface  IGreeter
' EXPECT LIVE   Method     FriendlyGreeter.Greet
' EXPECT DEAD   Method     FriendlyGreeter.Farewell
Public Interface IGreeter
    Sub Greet(name As String)
End Interface

Public Class FriendlyGreeter
    Implements IGreeter

    ' EXPECT LIVE — called via IGreeter.Greet() in Main
    Public Sub Greet(name As String) Implements IGreeter.Greet
        Console.WriteLine($"Hello, {name}!")
    End Sub

    ' EXPECT DEAD — never called from anywhere
    Public Sub Farewell(name As String)
        Console.WriteLine($"Goodbye, {name}!")
    End Sub

End Class

' ── Scenario 4: Field access patterns ────────────────────────────────────────
' _status   → assigned in SetStatus, never read    → write-only DEAD
' _stale    → never accessed at all                → fully dead DEAD
' _name     → written and read                     → LIVE
'
' EXPECT DEAD  Field  _status   (write-only — assigned but never read)
' EXPECT DEAD  Field  _stale
' EXPECT LIVE  Field  _name
Public Class FieldScenarios

    Private _status As String   ' write-only: assigned, never read
    Private _stale  As Integer  ' fully dead: never touched
    Private _name   As String   ' live: both written and read

    Public Sub SetStatus(s As String)
        _status = s   ' write-only
        _name   = s   ' write
    End Sub

    Public Function GetName() As String
        Return _name  ' read
    End Function

End Class

' ── Scenario 5: Unused parameter ─────────────────────────────────────────────
' unusedFlag is declared but never referenced inside ProcessItem.
'
' EXPECT DEAD  Parameter  unusedFlag (in ProcessItem)
' EXPECT LIVE  Parameter  id         (in ProcessItem)
Public Module ScenarioFive

    Public Sub ProcessItem(id As Integer, unusedFlag As Boolean)
        Console.WriteLine(id)   ' id is used; unusedFlag is not
    End Sub

End Module

' ── Scenario 6: Dead local variable ──────────────────────────────────────────
' deadLocal is declared and initialised but never referenced again.
'
' EXPECT DEAD  LocalVariable  deadLocal (in ComputeValue)
' EXPECT LIVE  LocalVariable  usedLocal (in ComputeValue)
Public Module ScenarioSix

    Public Sub ComputeValue()
        Dim deadLocal As Integer = 99   ' declared, never used
        Dim usedLocal As Integer = 42
        Console.WriteLine(usedLocal)
    End Sub

End Module

' ── Scenario 7: Targeted reflection detection (Fix 1) ────────────────────────
' SecretOperation — its name is the argument to GetMethod() in Main
'   → protected by ReflectionNames (LIVE)
'
' Description — its name appears in the string literal
'   "Please enter a Description for the item" in Main, but that string
'   is NOT a GetMethod/GetProperty/CallByName call.
'   OLD behaviour: protected (false negative) because naive match on any literal
'   NEW behaviour (Fix 1): correctly flagged DEAD
'
' EXPECT LIVE   Method  ReflectionTarget.SecretOperation
' EXPECT DEAD   Method  ReflectionTarget.Description
Public Class ReflectionTarget

    Public Sub SecretOperation()
        Console.WriteLine("Invoked via reflection")
    End Sub

    Public Sub Description()
        Console.WriteLine("I describe things")
    End Sub

    ' ✅ ADD THIS METHOD (forces System.Reflection usage)
    Public Function GetSecretMethodInfo() As MethodInfo
        Return Me.GetType().GetMethod("SecretOperation")
    End Function

End Class

' ── Scenario 8: CallByName late binding ──────────────────────────────────────
' PerformAction — its name is the 2nd arg to CallByName() in Main
'   → captured by TryExtractReflectionName (LIVE)
' InactiveAction — never called → DEAD
'
' EXPECT LIVE   Method  LateBindTarget.PerformAction
' EXPECT DEAD   Method  LateBindTarget.InactiveAction
Public Class LateBindTarget

    Public Sub PerformAction()
        Console.WriteLine("Invoked via CallByName")
    End Sub

    Public Sub InactiveAction()
        Console.WriteLine("Never called")
    End Sub

End Class

' ── Scenario 9: Dead enum member ─────────────────────────────────────────────
' Active and Pending are used in Main; Cancelled is not.
'
' EXPECT DEAD  EnumMember  OrderStatus.Cancelled
Public Enum OrderStatus
    Active
    Cancelled   ' never referenced
    Pending
End Enum

' ── Scenario 10: Dead constant ───────────────────────────────────────────────
' MaxItems is printed in Main; Timeout is never used.
'
' EXPECT DEAD  Constant  AppConstants.Timeout
Public Module AppConstants
    Public Const MaxItems  As Integer = 100   ' used in Main
    Public Const Timeout   As Integer = 30    ' never used
End Module

' ── Scenario 11: Dead event ───────────────────────────────────────────────────
' DataReceived is wired and raised → LIVE
' ConnectionLost is never raised or handled → DEAD
'
' EXPECT DEAD  Event  EventSource.ConnectionLost
Public Class EventSource

    Public Event DataReceived()
    Public Event ConnectionLost()   ' never raised or handled

    Public Sub OnDataReceived()
        RaiseEvent DataReceived()
    End Sub

End Class
