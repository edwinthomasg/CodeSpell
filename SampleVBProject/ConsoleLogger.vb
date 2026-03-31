Public Class ConsoleLogger
    Implements ILogger

    Private ReadOnly _prefix As String

    Public Sub New()
        _prefix = "[LOG]"
    End Sub

    Public Sub New(prefix As String)
        _prefix = prefix
    End Sub

    Public Sub LogInfo(message As String) Implements ILogger.LogInfo
        Dim formattedMsg = FormatMessage("INFO", message)
        Console.WriteLine(formattedMsg)
    End Sub

    Public Sub LogError(message As String, ex As Exception) Implements ILogger.LogError
        Dim formattedMsg = FormatMessage("ERROR", message)
        Console.WriteLine(formattedMsg)
        If ex IsNot Nothing Then
            Console.WriteLine($"  Exception: {ex.Message}")
        End If
    End Sub

    Private Function FormatMessage(level As String, message As String) As String
        Return $"{_prefix} [{level}] {DateTime.Now:yyyy-MM-dd HH:mm:ss} - {message}"
    End Function
End Class
