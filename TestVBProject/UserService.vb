Public Class UserService
    Private ReadOnly _repo As IUserRepository

    Public Sub New(repo As IUserRepository)
        _repo = repo
    End Sub

    Public Function GetUser(id As Integer) As User
        Return _repo.GetById(id)
    End Function

    Public Sub CreateUser(name As String, email As String)
        Dim user As New User()
        user.Name = name
        user.Email = email
        _repo.Add(user)
    End Sub
End Class
