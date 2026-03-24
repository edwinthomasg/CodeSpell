Imports System.Reflection

Public Module ReflectionHelper

    ' ✅ USED
    Public Sub InvokeMethod(obj As Object, methodName As String)
        CallByName(obj, methodName, CallType.Method)
    End Sub

    ' ❌ UNUSED
    Public Sub UnusedHelper()
        Console.WriteLine("Dead helper")
    End Sub

End Module