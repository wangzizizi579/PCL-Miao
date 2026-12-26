Imports System.Net.Http

''' <summary>
''' 陶瓦联机（Terracotta）客户端封装。
''' 只与 terracotta.exe 内的本地 HTTP 服务通信，不直接操作 EasyTier。
''' 注意：模块级公开成员是全局可见的，名字不能用 Folder / Port 这类通用词，
''' 否则项目里 For Each Folder In ... 之类的循环变量会被当成该属性（BC30039）。
''' </summary>
Public Module ModTerracotta

    Public Const ExeFileName As String = "terracotta.exe"
    Public Const ResourceName As String = "Terracotta"

    ''' <summary>
    ''' 工作目录，以 \ 结尾。
    ''' </summary>
    Public ReadOnly Property WorkFolder As String
        Get
            Return Paths.AppDataThenName & "Terracotta\"
        End Get
    End Property

    Public ReadOnly Property ExeFullPath As String
        Get
            Return WorkFolder & ExeFileName
        End Get
    End Property

    ''' <summary>
    ''' 当前 HTTP 端口。0 表示未启动。
    ''' </summary>
    Public HttpPort As Integer = 0

    Private TcProcess As Process
    Private ReadOnly StartLock As New Object

    ''' <summary>
    ''' 确保陶瓦进程在运行并拿到端口。阻塞，需在工作线程调用。
    ''' </summary>
    Public Sub EnsureStarted()
        SyncLock StartLock
            '1. 本次会话已经起来了
            If HttpPort > 0 AndAlso PingPort(HttpPort) Then Return
            HttpPort = 0
            '2. 别的实例已在跑（锁文件里有端口），直接复用
            Dim LockedPort As Integer = ReadLockPort()
            If LockedPort > 0 AndAlso PingPort(LockedPort) Then
                HttpPort = LockedPort
                Logger.Info($"复用已在运行的陶瓦联机实例，端口 {LockedPort}")
                Return
            End If
            '3. 释放内置二进制（内容一致时 ExtractResources 直接返回，不重写）
            DirectoryUtils.Create(WorkFolder)
            ExtractResources(ExeFullPath, ResourceName)
            '4. 以 --hmcl 引导模式启动，等它把端口写进文件
            Dim PortFile As String = Path.Combine(Path.GetTempPath(), "pcl-terracotta-port.json")
            FileUtils.Delete(PortFile)
            Dim Info As New ProcessStartInfo(ExeFullPath) With {
                .WorkingDirectory = WorkFolder,
                .UseShellExecute = False,
                .CreateNoWindow = True,
                .Arguments = $"--hmcl ""{PortFile}"""
            }
            Logger.Info($"启动陶瓦联机：{ExeFullPath} {Info.Arguments}")
            TcProcess = Process.Start(Info)
            '官方文档：引导进程最长 8 秒；这里宽限到 15 秒
            For i = 1 To 300
                Thread.Sleep(50)
                If FileUtils.Exists(PortFile) Then
                    Try
                        Dim P As Integer = FileUtils.ReadAsString(PortFile).DeserializeJson()("port").ToObject(Of Integer)
                        If P > 0 AndAlso PingPort(P) Then
                            HttpPort = P
                            Logger.Info($"陶瓦联机已就绪，HTTP 端口 {P}")
                            Return
                        End If
                    Catch
                        '文件刚落地、内容未写完，下一轮再试
                    End Try
                End If
            Next
            '引导进程写完端口文件后会以退出码 0 正常退出，真正持端口的是它 fork 出的子进程，
            '因此 HasExited 不能当作失败判据，只能作为超时报错时的附加信息。
            Dim Extra As String = ""
            If TcProcess IsNot Nothing AndAlso TcProcess.HasExited Then Extra = $"（引导进程退出码 {TcProcess.ExitCode}）"
            Throw New Exception($"等待陶瓦联机启动超时（15 秒）{Extra}。请确认 terracotta.exe 为 x86_64 版本且系统有 vcruntime140.dll。")
        End SyncLock
    End Sub

    ''' <summary>
    ''' 该端口上是否有活着的陶瓦。
    ''' </summary>
    Public Function PingPort(P As Integer) As Boolean
        If P <= 0 Then Return False
        '只做 TCP 连接探测，不发 HTTP：不产生超时异常，也不打断调试器
        Dim Client As New Net.Sockets.TcpClient
        Try
            If Not Client.ConnectAsync("127.0.0.1", P).Wait(800) Then Return False
            Return Client.Connected
        Catch
            Return False
        Finally
            Client.Dispose()
        End Try
    End Function

    ''' <summary>
    ''' 读 %TEMP%\terracotta\terracotta.lock 里的端口（2 字节大端）。
    ''' </summary>
    Private Function ReadLockPort() As Integer
        Try
            Dim LockPath As String = Path.Combine(Path.GetTempPath(), "terracotta", "terracotta.lock")
            If Not File.Exists(LockPath) Then Return 0
            '该文件被陶瓦以可共享写入的方式占着，必须 FileShare.ReadWrite 才读得到
            Dim Bytes(1) As Byte
            Using Fs As New IO.FileStream(LockPath, IO.FileMode.Open, IO.FileAccess.Read, IO.FileShare.ReadWrite)
                If Fs.Length < 2 Then Return 0
                If Fs.Read(Bytes, 0, 2) < 2 Then Return 0
            End Using
            Return (CInt(Bytes(0)) << 8) Or CInt(Bytes(1))
        Catch
            Return 0
        End Try
    End Function

    ''' <summary>
    ''' 读一次 /state。失败抛异常，调用方据此判断进程是否还在。
    ''' </summary>
    Public Function GetState() As TcState
        Dim Raw As String = NetRequestByClient($"http://127.0.0.1:{HttpPort}/state", Timeout:=3000, MakeLog:=False, RequireJson:=True)
        Return TcState.Parse(Raw.DeserializeJson())
    End Function

    ''' <summary>
    ''' 以房主身份开房。
    ''' </summary>
    Public Sub CmdScanning(Optional Player As String = Nothing)
        Dim Target As String = $"http://127.0.0.1:{HttpPort}/state/scanning"
        If Not String.IsNullOrWhiteSpace(Player) Then Target &= "?player=" & Uri.EscapeDataString(Player)
        NetRequestByClient(Target, Timeout:=5000, MakeLog:=False)
    End Sub

    ''' <summary>
    ''' 以加入方身份加入房间。房间码格式错或状态不对会抛异常。
    ''' </summary>
    Public Sub CmdGuesting(Room As String, Optional Player As String = Nothing)
        Dim Target As String = $"http://127.0.0.1:{HttpPort}/state/guesting?room={Uri.EscapeDataString(Room)}"
        If Not String.IsNullOrWhiteSpace(Player) Then Target &= "&player=" & Uri.EscapeDataString(Player)
        Try
            NetRequestByClient(Target, Timeout:=8000, MakeLog:=False)
        Catch ex As HttpRequestCodeException
            Throw New Exception($"加入房间被拒绝（HTTP {CInt(ex.StatusCode)}）。可能房间码格式不对，或当前不处于待机状态。", ex)
        End Try
    End Sub

    ''' <summary>
    ''' 重置为待机。异常恢复、退出房间时调用。
    ''' </summary>
    Public Sub CmdReset()
        If HttpPort <= 0 Then Return
        Try
            NetRequestByClient($"http://127.0.0.1:{HttpPort}/state/ide", Timeout:=3000, MakeLog:=False)
        Catch ex As Exception
            Logger.Warn(ex, "重置陶瓦联机状态失败")
        End Try
    End Sub

    ''' <summary>
    ''' 优雅退出陶瓦进程。只在用户明确要求彻底退出时调用。
    ''' </summary>
    Public Sub CmdQuit()
        If HttpPort <= 0 Then Return
        Try
            NetRequestByClient($"http://127.0.0.1:{HttpPort}/panic?peaceful=true", Timeout:=3000, MakeLog:=False)
        Catch ex As Exception
            Logger.Warn(ex, "退出陶瓦联机失败")
        End Try
        HttpPort = 0
    End Sub

    ''' <summary>
    ''' 取 application.log，供导出日志使用。
    ''' </summary>
    Public Function FetchLog() As String
        If HttpPort <= 0 Then Return ""
        Try
            Return NetRequestByClient($"http://127.0.0.1:{HttpPort}/log?fetch=true", Timeout:=5000, MakeLog:=False)
        Catch ex As Exception
            Return "获取日志失败：" & ex.Message
        End Try
    End Function

End Module

''' <summary>
''' 房间成员。
''' </summary>
Public Class TcProfile
    Public MachineId As String
    Public Name As String
    Public Vendor As String
    ''' <summary>HOST / LOCAL / GUEST。</summary>
    Public Kind As String
End Class

''' <summary>
''' /state 的一次快照。
''' </summary>
Public Class TcState
    Public State As String = "waiting"
    Public Index As Integer = -1
    Public Room As String
    Public Url As String
    Public Difficulty As String
    Public ExceptionType As Integer = -1
    Public Profiles As New List(Of TcProfile)

    Public ReadOnly Property IsHost As Boolean
        Get
            Return State IsNot Nothing AndAlso State.StartsWithF("host-")
        End Get
    End Property

    Public ReadOnly Property IsGuest As Boolean
        Get
            Return State IsNot Nothing AndAlso State.StartsWithF("guest-")
        End Get
    End Property

    Public Shared Function Parse(Json As JObject) As TcState
        Dim Result As New TcState
        If Json Is Nothing Then Return Result
        If Json("state") IsNot Nothing Then Result.State = Json("state").ToString
        If Json("index") IsNot Nothing Then Result.Index = Json("index").ToObject(Of Integer)
        If Json("room") IsNot Nothing Then Result.Room = Json("room").ToString
        If Json("url") IsNot Nothing Then Result.Url = Json("url").ToString
        If Json("difficulty") IsNot Nothing Then Result.Difficulty = Json("difficulty").ToString
        If Json("type") IsNot Nothing Then Result.ExceptionType = Json("type").ToObject(Of Integer)
        If TypeOf Json("profiles") Is JArray Then
            For Each Item As JToken In CType(Json("profiles"), JArray)
                Dim P As New TcProfile
                If Item("machine_id") IsNot Nothing Then P.MachineId = Item("machine_id").ToString
                If Item("name") IsNot Nothing Then P.Name = Item("name").ToString
                If Item("vendor") IsNot Nothing Then P.Vendor = Item("vendor").ToString
                If Item("kind") IsNot Nothing Then P.Kind = Item("kind").ToString
                Result.Profiles.Add(P)
            Next
        End If
        Return Result
    End Function
End Class
