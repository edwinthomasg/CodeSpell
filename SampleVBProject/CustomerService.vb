Public Class CustomerService
    Private ReadOnly _repository As IRepository(Of Customer)
    Private ReadOnly _logger As ILogger

    Public Sub New(repository As IRepository(Of Customer), logger As ILogger)
        _repository = repository
        _logger = logger
    End Sub

    Public Function GetCustomer(id As Integer) As Customer
        Dim customer = _repository.GetById(id)
        If customer Is Nothing Then
            _logger.LogError($"Customer not found: {id}", Nothing)
        End If
        Return customer
    End Function

    Public Sub RegisterCustomer(name As String, email As String)
        Dim newCustomer As New Customer(name, email)
        _repository.Save(newCustomer)
        _logger.LogInfo($"Registered new customer: {newCustomer.GetDisplayName()}")
    End Sub

    Public Function GetAllActive() As List(Of Customer)
        Dim all = _repository.GetAll()
        Return all.Where(Function(c) c.IsActive).ToList()
    End Function

    Public Sub DeactivateCustomer(id As Integer)
        Dim customer = _repository.GetById(id)
        If customer IsNot Nothing Then
            customer.IsActive = False
            _repository.Save(customer)
            _logger.LogInfo($"Deactivated customer: {id}")
        End If
    End Sub
End Class
