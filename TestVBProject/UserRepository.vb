Public Class UserRepository
    Implements IUserRepository

    Private ReadOnly _users As New List(Of User)

    Public Function GetById(id As Integer) As User Implements IUserRepository.GetById
        Return _users.FirstOrDefault(Function(u) u.Id = id)
    End Function

    Public Sub Add(user As User) Implements IUserRepository.Add
        _users.Add(user)
    End Sub

    Public Sub Remove(id As Integer) Implements IUserRepository.Remove
        Dim user = GetById(id)
        If user IsNot Nothing Then
            _users.Remove(user)
        End If
    End Sub
End Class
