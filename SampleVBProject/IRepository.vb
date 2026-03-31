Public Interface IRepository(Of T)
    Function GetById(id As Integer) As T
    Function GetAll() As List(Of T)
    Sub Save(entity As T)
    Sub Delete(id As Integer)
End Interface

Public Interface ILogger
    Sub LogInfo(message As String)
    Sub LogError(message As String, ex As Exception)
End Interface
