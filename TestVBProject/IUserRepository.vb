Public Interface IUserRepository
    Function GetById(id As Integer) As User
    Sub Add(user As User)
    Sub Remove(id As Integer)
End Interface
