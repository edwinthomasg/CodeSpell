Imports System
Imports System.Text ' ❌ UNUSED IMPORT

Module Program

    Sub Main()
        Console.WriteLine("Hello World")

        Dim result = Add(1, 2) ' ✅ USED METHOD
        Console.WriteLine(result)
    End Sub

    ' ✅ USED METHOD
    Function Add(a As Integer, b As Integer) As Integer
        Return a + b
    End Function

    ' ❌ UNUSED METHOD
    Function Subtract(a As Integer, b As Integer) As Integer
        Return a - b
    End Function

    ' ❌ UNUSED METHOD (with unused variable)
    Sub Sample()
        Dim x As Integer = 10 ' ❌ UNUSED VARIABLE
    End Sub

End Module

' ❌ UNUSED CLASS
Public Class Helper
    Public Sub DoWork()
        Console.WriteLine("Doing work")
    End Sub
End Class

' ❌ UNUSED ENUM
Public Enum Status
    Active
    Inactive
End Enum

' ❌ UNUSED CONSTANT
Public Module Constants
    Public Const AppName As String = "TestApp"
End Module