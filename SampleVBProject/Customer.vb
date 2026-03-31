Public Class Customer
    Public Property Id As Integer
    Public Property Name As String
    Public Property Email As String
    Public Property IsActive As Boolean

    Public Sub New()
    End Sub

    Public Sub New(name As String, email As String)
        Me.Name = name
        Me.Email = email
        Me.IsActive = True
    End Sub

    Public Function GetDisplayName() As String
        Return $"{Name} ({Email})"
    End Function
End Class

Public Class Order
    Public Property Id As Integer
    Public Property CustomerId As Integer
    Public Property Total As Decimal
    Public Property OrderDate As DateTime

    Private ReadOnly _items As New List(Of OrderItem)

    Public ReadOnly Property Items As IReadOnlyList(Of OrderItem)
        Get
            Return _items
        End Get
    End Property

    Public Sub AddItem(item As OrderItem)
        _items.Add(item)
        Total += item.Price * item.Quantity
    End Sub
End Class

Public Class OrderItem
    Public Property ProductName As String
    Public Property Price As Decimal
    Public Property Quantity As Integer
End Class
