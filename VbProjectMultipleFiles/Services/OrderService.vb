Imports VbProjectMultipleFiles.Repositories

Namespace Services

    ' ✅ USED (via interface)
    Public Class OrderService
        Implements IOrderService

        Private ReadOnly _repo As OrderRepository

        Public Sub New(repo As OrderRepository)
            _repo = repo
        End Sub

        ' ✅ USED
        Public Sub CreateOrder(amount As Integer) Implements IOrderService.CreateOrder
            _repo.Save(amount)
        End Sub

        ' ❌ UNUSED
        Public Sub CancelOrder(id As Integer)
            Console.WriteLine("Cancel not used")
        End Sub

    End Class

End Namespace