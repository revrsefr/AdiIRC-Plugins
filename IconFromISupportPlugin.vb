Imports AdiIRCAPI
Imports System
Imports System.Collections
Imports System.Collections.Generic
Imports System.Drawing
Imports System.IO
Imports System.Net
Imports System.Runtime.InteropServices
Imports System.Security.Cryptography
Imports System.Text

Public Class IconFromISupportPlugin
    Implements IPlugin

    Public ReadOnly Property Name As String Implements IPlugin.Name
        Get
            Return "ISUPPORT ICON"
        End Get
    End Property

    Public ReadOnly Property Description As String Implements IPlugin.Description
        Get
            Return "Applies IRCv3 ISUPPORT ICON to server windows."
        End Get
    End Property

    Public ReadOnly Property Author As String Implements IPlugin.Author
        Get
            Return ""
        End Get
    End Property

    Public ReadOnly Property Version As String Implements IPlugin.Version
        Get
            Return "1.0"
        End Get
    End Property

    Public ReadOnly Property Email As String Implements IPlugin.Email
        Get
            Return ""
        End Get
    End Property

    Public Property Host As IPluginHost Implements IPlugin.Host

    Public Property Tools As ITools Implements IPlugin.Tools

    Private _pluginHost As IPluginHost
    Private _cacheDir As String
    Private ReadOnly _serverIcons As New Dictionary(Of String, ServerIconInfo)(StringComparer.OrdinalIgnoreCase)
    Private ReadOnly _serverUrls As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)

    Private Class ServerIconInfo
        Public Property SmallIcon As Icon
        Public Property LargeIcon As Icon
        Public Property Url As String
    End Class

    Public Sub Initialize() Implements IPlugin.Initialize
        _pluginHost = Host
        If _pluginHost Is Nothing Then
            Return
        End If

        _cacheDir = Path.Combine(_pluginHost.ConfigFolder, "IconFromISupport")
        Directory.CreateDirectory(_cacheDir)

        AddHandler _pluginHost.OnRawData, AddressOf OnRawData
    End Sub

    Public Sub Dispose() Implements IPlugin.Dispose
        If _pluginHost IsNot Nothing Then
            RemoveHandler _pluginHost.OnRawData, AddressOf OnRawData
        End If

        For Each info As ServerIconInfo In _serverIcons.Values
            If info.SmallIcon IsNot Nothing Then
                info.SmallIcon.Dispose()
            End If

            If info.LargeIcon IsNot Nothing Then
                info.LargeIcon.Dispose()
            End If
        Next

        _serverIcons.Clear()
        _serverUrls.Clear()
    End Sub

    Private Sub OnRawData(sender As Object, argument As RawDataArgs)
        If argument Is Nothing OrElse argument.Server Is Nothing OrElse argument.Bytes Is Nothing Then
            Return
        End If

        Dim rawLine As String = DecodeRawLine(argument)
        Dim iconUrl As String = TryGetIconUrlFromIsupport(rawLine)
        If String.IsNullOrWhiteSpace(iconUrl) Then
            Return
        End If

        UpdateIconForServer(argument.Server, iconUrl)
    End Sub

    Private Function DecodeRawLine(argument As RawDataArgs) As String
        Dim encoding As Encoding = Nothing
        If argument IsNot Nothing AndAlso argument.Server IsNot Nothing Then
            encoding = argument.Server.Encoding
        End If

        If encoding Is Nothing Then
            encoding = Encoding.UTF8
        End If

        Dim text As String = encoding.GetString(argument.Bytes)
        Return text.TrimEnd(New Char() {Convert.ToChar(13), Convert.ToChar(10)})
    End Function

    Private Function TryGetIconUrlFromIsupport(rawLine As String) As String
        If String.IsNullOrWhiteSpace(rawLine) Then
            Return Nothing
        End If

        Dim working As String = rawLine.Trim()
        If working.StartsWith(":") Then
            Dim spaceIndex As Integer = working.IndexOf(" "c)
            If spaceIndex = -1 Then
                Return Nothing
            End If

            working = working.Substring(spaceIndex + 1)
        End If

        Dim tokens As String() = working.Split(" "c)
        Dim paramTokens As New List(Of String)()
        For Each token As String In tokens
            If String.IsNullOrEmpty(token) Then
                Continue For
            End If

            If token.StartsWith(":") Then
                Exit For
            End If

            paramTokens.Add(token)
        Next

        If paramTokens.Count = 0 Then
            Return Nothing
        End If

        If Not String.Equals(paramTokens(0), "005", StringComparison.Ordinal) Then
            Return Nothing
        End If

        Dim iconUrl As String = Nothing
        Dim draftUrl As String = Nothing
        For i As Integer = 1 To paramTokens.Count - 1
            Dim token As String = paramTokens(i)
            If token.StartsWith("draft/ICON=", StringComparison.OrdinalIgnoreCase) Then
                draftUrl = token.Substring("draft/ICON=".Length)
            ElseIf token.StartsWith("ICON=", StringComparison.OrdinalIgnoreCase) Then
                iconUrl = token.Substring("ICON=".Length)
            End If
        Next

        If Not String.IsNullOrWhiteSpace(draftUrl) Then
            Return draftUrl
        End If

        Return iconUrl
    End Function

    Private Sub UpdateIconForServer(server As IServer, iconUrl As String)
        If String.IsNullOrWhiteSpace(iconUrl) Then
            Return
        End If

        Dim key As String = GetServerKey(server)
        Dim existingUrl As String = Nothing
        If _serverUrls.TryGetValue(key, existingUrl) AndAlso String.Equals(existingUrl, iconUrl, StringComparison.OrdinalIgnoreCase) Then
            ApplyIconsToServerWindows(server)
            Return
        End If

        Dim iconPath As String = DownloadIcon(iconUrl)
        If String.IsNullOrEmpty(iconPath) Then
            Return
        End If

        Dim iconInfo As ServerIconInfo = CreateIconInfo(iconPath, iconUrl)
        If iconInfo Is Nothing Then
            Return
        End If

        _serverUrls(key) = iconUrl
        If _serverIcons.ContainsKey(key) Then
            Dim oldInfo As ServerIconInfo = _serverIcons(key)
            If oldInfo.SmallIcon IsNot Nothing Then
                oldInfo.SmallIcon.Dispose()
            End If

            If oldInfo.LargeIcon IsNot Nothing Then
                oldInfo.LargeIcon.Dispose()
            End If

            _serverIcons(key) = iconInfo
        Else
            _serverIcons.Add(key, iconInfo)
        End If

        ApplyIconsToServerWindows(server)
        UpdateMainWindowIconForActiveServer(server)
    End Sub

    Private Sub UpdateMainWindowIconForActiveServer(server As IServer)
        If _pluginHost Is Nothing OrElse server Is Nothing Then
            Return
        End If

        Dim activeWindow As IWindow = _pluginHost.ActiveIWindow
        If activeWindow Is Nothing OrElse activeWindow.Server Is Nothing Then
            Return
        End If

        If Not String.Equals(GetServerKey(activeWindow.Server), GetServerKey(server), StringComparison.OrdinalIgnoreCase) Then
            Return
        End If

        Dim info As ServerIconInfo = Nothing
        If _serverIcons.TryGetValue(GetServerKey(server), info) Then
            ApplyIconToHandle(_pluginHost.MainWindowHandle, info)
        End If
    End Sub

    Private Sub ApplyIconsToServerWindows(server As IServer)
        Dim key As String = GetServerKey(server)
        Dim info As ServerIconInfo = Nothing
        If Not _serverIcons.TryGetValue(key, info) Then
            Return
        End If

        If server.Window IsNot Nothing Then
            ApplyIconToWindow(server.Window, info)
        End If

        If _pluginHost Is Nothing OrElse _pluginHost.GetWindows Is Nothing Then
            Return
        End If

        For Each item As Object In _pluginHost.GetWindows
            Dim window As IWindow = TryCast(item, IWindow)
            If window Is Nothing OrElse window.Server Is Nothing Then
                Continue For
            End If

            If String.Equals(GetServerKey(window.Server), key, StringComparison.OrdinalIgnoreCase) Then
                ApplyIconToWindow(window, info)
            End If
        Next
    End Sub

    Private Sub ApplyIconToWindow(window As IWindow, info As ServerIconInfo)
        If window Is Nothing Then
            Return
        End If

        ApplyIconToHandle(window.WindowHandle, info)
    End Sub

    Private Sub ApplyIconToHandle(handle As IntPtr, info As ServerIconInfo)
        If handle = IntPtr.Zero OrElse info Is Nothing Then
            Return
        End If

        SendMessage(handle, WM_SETICON, CType(ICON_SMALL, IntPtr), info.SmallIcon.Handle)
        SendMessage(handle, WM_SETICON, CType(ICON_BIG, IntPtr), info.LargeIcon.Handle)
    End Sub


    Private Function GetServerKey(server As IServer) As String
        If server Is Nothing Then
            Return String.Empty
        End If

        If Not String.IsNullOrWhiteSpace(server.ConnectionId) Then
            Return server.ConnectionId
        End If

        Return server.HostTarget
    End Function

    Private Function DownloadIcon(url As String) As String
        Dim uri As Uri = Nothing
        If Not Uri.TryCreate(url, UriKind.Absolute, uri) Then
            Log("ICON token is not a valid URL: " & url)
            Return Nothing
        End If

        Dim extension As String = Path.GetExtension(uri.AbsolutePath)

        Try
            Dim data As Byte()
            Dim contentType As String = Nothing
            Using client As New WebClient()
                client.Headers(HttpRequestHeader.UserAgent) = "AdiIRC-ISUPPORT-ICON"
                data = client.DownloadData(uri)
                If client.ResponseHeaders IsNot Nothing Then
                    contentType = client.ResponseHeaders(HttpResponseHeader.ContentType)
                End If
            End Using

            If String.IsNullOrWhiteSpace(contentType) AndAlso data IsNot Nothing AndAlso data.Length >= 8 Then
                Dim header As String = Encoding.ASCII.GetString(data, 0, Math.Min(data.Length, 256))
                If header.IndexOf("<html", StringComparison.OrdinalIgnoreCase) >= 0 OrElse header.IndexOf("<!doctype", StringComparison.OrdinalIgnoreCase) >= 0 Then
                    Log("ICON URL returned HTML, expected an image: " & url)
                    Return Nothing
                End If
            End If

            Dim mediaType As String = Nothing
            If Not String.IsNullOrWhiteSpace(contentType) Then
                Dim parts As String() = contentType.Split(";"c)
                mediaType = parts(0).Trim().ToLowerInvariant()
                If mediaType = "text/html" OrElse mediaType = "application/xhtml+xml" Then
                    Log("ICON URL returned HTML, expected an image: " & url)
                    Return Nothing
                End If
            End If

            If String.Equals(extension, ".svg", StringComparison.OrdinalIgnoreCase) OrElse String.Equals(mediaType, "image/svg+xml", StringComparison.OrdinalIgnoreCase) Then
                Log("ICON image format not supported (SVG): " & url)
                Return Nothing
            End If

            If String.IsNullOrWhiteSpace(extension) OrElse String.Equals(extension, ".html", StringComparison.OrdinalIgnoreCase) Then
                Dim derivedExtension As String = GetExtensionFromContentType(mediaType)
                If Not String.IsNullOrWhiteSpace(derivedExtension) Then
                    extension = derivedExtension
                ElseIf String.IsNullOrWhiteSpace(extension) Then
                    extension = ".img"
                End If
            End If

            If String.Equals(extension, ".svg", StringComparison.OrdinalIgnoreCase) Then
                Log("ICON image format not supported (SVG): " & url)
                Return Nothing
            End If

            Dim cacheName As String = HashUrl(url) & extension
            Dim cachePath As String = Path.Combine(_cacheDir, cacheName)

            If File.Exists(cachePath) Then
                Return cachePath
            End If

            Dim tempPath As String = cachePath & ".download"
            File.WriteAllBytes(tempPath, data)
            File.Move(tempPath, cachePath)

            If Not String.Equals(extension, ".ico", StringComparison.OrdinalIgnoreCase) Then
                Dim icoPath As String = Path.Combine(_cacheDir, HashUrl(url) & ".ico")
                If File.Exists(icoPath) Then
                    Return icoPath
                End If

                Try
                    Using fs As New FileStream(cachePath, FileMode.Open, FileAccess.Read, FileShare.Read)
                        Using source As Image = Image.FromStream(fs)
                            Using iconStream As New FileStream(icoPath, FileMode.Create, FileAccess.Write)
                                Dim icon As Icon = CreateIconFromImage(source, 32, 32)
                                icon.Save(iconStream)
                                icon.Dispose()
                            End Using
                        End Using
                    End Using
                    Return icoPath
                Catch ex As OutOfMemoryException
                    Log("ICON image format not supported (decoder error).")
                Catch ex As Exception
                    Log("Failed to convert ICON to .ico: " & ex.Message)
                End Try
            End If

            Return cachePath
        Catch ex As Exception
            Log("Failed to download ICON URL: " & ex.Message)
            Return Nothing
        End Try
    End Function

    Private Function GetExtensionFromContentType(contentType As String) As String
        If String.IsNullOrWhiteSpace(contentType) Then
            Return Nothing
        End If

        Select Case contentType
            Case "image/x-icon", "image/vnd.microsoft.icon"
                Return ".ico"
            Case "image/png"
                Return ".png"
            Case "image/jpeg", "image/jpg"
                Return ".jpg"
            Case "image/gif"
                Return ".gif"
            Case "image/webp"
                Return ".webp"
            Case "image/svg+xml"
                Return ".svg"
        End Select

        Return Nothing
    End Function

    Private Function CreateIconInfo(iconPath As String, url As String) As ServerIconInfo
        Try
            Dim extension As String = Path.GetExtension(iconPath)
            If String.Equals(extension, ".ico", StringComparison.OrdinalIgnoreCase) Then
                Dim smallIcon As New Icon(iconPath, New Size(16, 16))
                Dim largeIcon As New Icon(iconPath, New Size(32, 32))

                Return New ServerIconInfo With {
                    .SmallIcon = smallIcon,
                    .LargeIcon = largeIcon,
                    .Url = url
                }
            End If

            Using fs As New FileStream(iconPath, FileMode.Open, FileAccess.Read, FileShare.Read)
                Using source As Image = Image.FromStream(fs)
                    Dim small As Icon = CreateIconFromImage(source, 16, 16)
                    Dim large As Icon = CreateIconFromImage(source, 32, 32)

                    Return New ServerIconInfo With {
                        .SmallIcon = small,
                        .LargeIcon = large,
                        .Url = url
                    }
                End Using
            End Using
        Catch ex As OutOfMemoryException
            Log("ICON image format not supported (decoder error).")
            Return Nothing
        Catch ex As Exception
            Log("ICON image format not supported: " & ex.Message)
            Return Nothing
        End Try
    End Function

    Private Function CreateIconFromImage(source As Image, width As Integer, height As Integer) As Icon
        Dim bitmap As New Bitmap(source, New Size(width, height))
        Dim iconHandle As IntPtr = bitmap.GetHicon()
        Dim icon As Icon = Icon.FromHandle(iconHandle)
        Dim cloned As Icon = CType(icon.Clone(), Icon)

        icon.Dispose()
        bitmap.Dispose()
        DestroyIcon(iconHandle)

        Return cloned
    End Function

    Private Function HashUrl(url As String) As String
        Using sha1 As SHA1 = SHA1.Create()
            Dim bytes As Byte() = Encoding.UTF8.GetBytes(url)
            Dim hash As Byte() = sha1.ComputeHash(bytes)
            Dim builder As New StringBuilder(hash.Length * 2)

            For Each b As Byte In hash
                builder.Append(b.ToString("x2"))
            Next

            Return builder.ToString()
        End Using
    End Function

    Private Sub Log(message As String)
        If _pluginHost Is Nothing OrElse _pluginHost.ActiveIWindow Is Nothing Then
            Return
        End If

        Dim textView As ITextView = _pluginHost.ActiveIWindow.TextView
        If textView Is Nothing Then
            Return
        End If

        textView.Add("[ISUPPORT ICON] " & message, 0, "")
    End Sub

    Private Const WM_SETICON As Integer = &H80
    Private Const ICON_SMALL As Integer = 0
    Private Const ICON_BIG As Integer = 1

    <DllImport("user32.dll", CharSet:=CharSet.Auto)>
    Private Shared Function SendMessage(hWnd As IntPtr, msg As Integer, wParam As IntPtr, lParam As IntPtr) As IntPtr
    End Function

    <DllImport("user32.dll", SetLastError:=True)>
    Private Shared Function DestroyIcon(hIcon As IntPtr) As Boolean
    End Function
End Class
