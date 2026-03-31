Imports System

Module Program
    Sub Main(args As String())
        Dim logger As ILogger = New ConsoleLogger("[APP]")
        Dim repo As New CustomerRepository(logger)
        Dim service As New CustomerService(repo, logger)

        ' Register some customers
        service.RegisterCustomer("Alice Smith", "alice@example.com")
        service.RegisterCustomer("Bob Jones", "bob@example.com")

        ' Get active customers
        Dim active = service.GetAllActive()
        For Each c In active
            Console.WriteLine(c.GetDisplayName())
        Next

        ' Deactivate a customer
        service.DeactivateCustomer(1)

        ' Create an order
        Dim order As New Order()
        order.CustomerId = 1
        Dim item As New OrderItem()
        item.ProductName = "Widget"
        item.Price = 9.99D
        item.Quantity = 2
        order.AddItem(item)

        Console.WriteLine($"Order total: {order.Total}")
    End Sub
End Module
