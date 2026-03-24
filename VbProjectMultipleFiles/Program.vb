Imports System
Imports System.Text ' ❌ UNUSED
Imports System.Collections.Generic ' ❌ UNUSED
Imports VbProjectMultipleFiles.Controllers
Imports VbProjectMultipleFiles.Services
Imports VbProjectMultipleFiles.Repositories

Module Program

    Sub Main()
        Dim repo As New OrderRepository()
        Dim service As IOrderService = New OrderService(repo)
        Dim controller As New OrderController(service)

        controller.ProcessOrder()

        ' ✅ Reflection usage
        ReflectionHelper.InvokeMethod(controller, "HiddenMethod")
    End Sub

End Module
