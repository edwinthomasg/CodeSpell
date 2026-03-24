Imports VbProjectMultipleFiles.Services

Namespace Controllers

    Public Class OrderController

        Private ReadOnly _service As IOrderService

        Public Sub New(service As IOrderService)
            _service = service
        End Sub

        ' ✅ USED
        Public Sub ProcessOrder()
            _service.CreateOrder(100)
        End Sub

        ' ⚠️ Used via reflection
        Public Sub HiddenMethod()
            Console.WriteLine("Invoked via reflection")
        End Sub

        ' ❌ UNUSED
        Public Sub UnusedControllerMethod()
            Console.WriteLine("Dead")
        End Sub

    End Class

End Namespace