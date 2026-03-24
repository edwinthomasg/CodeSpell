Namespace Repositories

    ' ✅ USED
    Public Class OrderRepository

        Public Sub Save(amount As Integer)
            Console.WriteLine("Saved: " & amount)
        End Sub

        ' ❌ UNUSED
        Public Sub Delete(id As Integer)
            Console.WriteLine("Deleted")
        End Sub

    End Class

End Namespace