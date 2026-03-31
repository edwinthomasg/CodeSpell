Public Class CustomerRepository
    Implements IRepository(Of Customer)

    Private ReadOnly _customers As New List(Of Customer)
    Private ReadOnly _logger As ILogger

    Public Sub New(logger As ILogger)
        _logger = logger
    End Sub

    Public Function GetById(id As Integer) As Customer Implements IRepository(Of Customer).GetById
        _logger.LogInfo($"Getting customer by ID: {id}")
        Return _customers.FirstOrDefault(Function(c) c.Id = id)
    End Function

    Public Function GetAll() As List(Of Customer) Implements IRepository(Of Customer).GetAll
        _logger.LogInfo("Getting all customers")
        Return _customers.ToList()
    End Function

    Public Sub Save(entity As Customer) Implements IRepository(Of Customer).Save
        Dim existing = _customers.FirstOrDefault(Function(c) c.Id = entity.Id)
        If existing IsNot Nothing Then
            _customers.Remove(existing)
        End If
        _customers.Add(entity)
        _logger.LogInfo($"Saved customer: {entity.GetDisplayName()}")
    End Sub

    Public Sub Delete(id As Integer) Implements IRepository(Of Customer).Delete
        Dim customer = GetById(id)
        If customer IsNot Nothing Then
            _customers.Remove(customer)
            _logger.LogInfo($"Deleted customer: {id}")
        End If
    End Sub

    Public Function FindByEmail(email As String) As Customer
        Return _customers.FirstOrDefault(Function(c) c.Email = email)
    End Function
End Class
