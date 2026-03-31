Module Program
    Sub Main(args As String())
        Dim repo As New UserRepository()
        Dim service As New UserService(repo)

        service.CreateUser("Alice", "alice@test.com")

        Dim user = service.GetUser(1)
        If user IsNot Nothing Then
            Console.WriteLine(user.Name)
        End If
    End Sub
End Module
