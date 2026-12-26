' PCL Miao 自建服务器接入：从自己的服务器获取启动器更新与公告
' 配置地址：<服务器地址>/config.json，服务器地址在 设置 → 更新与公告服务器 中填写
' 结构约定见项目根目录的 服务器接入说明.md

Imports Newtonsoft.Json.Linq

Friend Module ModServer

#Region "配置获取"

    ''' <summary>
    ''' 联网获取的服务器配置。若获取失败或仍在获取中，可能为 Nothing。
    ''' </summary>
    Public ServerConfig As JObject

    ''' <summary>
    ''' 服务器配置加载器。启动时自动刷新，一小时内复用结果。
    ''' </summary>
    Public ServerLoader As New LoaderTask(Of Integer, Integer)("PCL Miao 服务器配置", Sub() ServerConfigRefreshAndHandle(), Priority:=ThreadPriority.BelowNormal) With
        {.ReloadTimeout = 1000 * 60 * 60}

    ''' <summary>
    ''' 服务器根地址。为空代表未启用更新与公告功能。
    ''' </summary>
    Friend ReadOnly Property ServerBaseUrl As String
        Get
            Dim Raw As String = Settings.Get(Of String)("ServerBaseUrl").Trim()
            If Raw = "" Then Return ""
            Return Raw.TrimEnd("/"c) & "/"
        End Get
    End Property

    ''' <summary>
    ''' 服务器配置文件地址。
    ''' </summary>
    Friend ReadOnly Property ServerConfigUrl As String
        Get
            Dim Base As String = ServerBaseUrl
            Return If(Base = "", "", Base & "config.json")
        End Get
    End Property

    ''' <summary>
    ''' 刷新配置，随后处理公告与更新。由 ServerLoader 在后台线程调用。
    ''' </summary>
    Private Sub ServerConfigRefreshAndHandle()
        ServerConfigRefresh()
        If ServerConfig Is Nothing Then Return
        ServerNoticeShow(False)
        ServerCheckUpdate(False)
    End Sub

    ''' <summary>
    ''' 拉取并解析服务器配置。可能抛出异常，由调用方处理。
    ''' </summary>
    Private Sub ServerConfigRefresh()
        Dim Url As String = ServerConfigUrl
        If Url = "" Then
            ServerConfig = Nothing
            Return
        End If
        Try
            Dim Raw As String = NetRequestByClientRetry(Url, Accept:="application/json", RequireJson:=True)
            ServerConfig = JObject.Parse(Raw)
            Logger.Info($"已获取更新与公告服务器配置：{Url}")
        Catch ex As Exception
            ServerConfig = Nothing
            Logger.Warn(ex, $"获取更新与公告服务器配置失败：{Url}")
        End Try
    End Sub

#End Region

#Region "公告"

    Private Class ServerNotice
        Public Id As String
        Public Title As String
        Public Content As String
        Public IsImportant As Boolean
    End Class

    ''' <summary>
    ''' 显示服务器公告。IsManual 为 True 时忽略已读记录与公告设置。
    ''' </summary>
    Friend Sub ServerNoticeShow(IsManual As Boolean)
        If IsManual Then
            If ServerBaseUrl = "" Then
                Hint("请先在 设置 → 更新与公告服务器 中填写服务器地址。", HintType.Red)
                Return
            End If
            Try
                ServerLoader.WaitForExit(IsForceRestart:=True)
            Catch ex As Exception
                Hint($"获取公告失败：{ex.Message}", HintType.Red)
                Return
            End Try
        ElseIf ServerConfig Is Nothing Then
            Return
        End If
        Dim Notices As List(Of ServerNotice) = ServerNoticeParse(ServerConfig?("Notice"))
        If Notices.Count = 0 Then
            If IsManual Then Hint("服务器目前没有公告。")
            Return
        End If
        Dim Mode As Integer = Settings.Get(Of Integer)("SystemSystemActivity")
        If Not IsManual AndAlso Mode = 2 Then Return
        '筛选
        Dim ReadIds As String = "|" & Settings.Get(Of String)("ServerNoticeRead") & "|"
        Dim Selected As New List(Of ServerNotice)
        For Each Notice As ServerNotice In Notices
            If Not IsManual AndAlso Not String.IsNullOrWhiteSpace(Notice.Id) AndAlso ReadIds.Contains("|" & Notice.Id & "|") Then Continue For
            If Not IsManual AndAlso Mode = 1 AndAlso Not Notice.IsImportant Then Continue For
            Selected.Add(Notice)
        Next
        If Selected.Count = 0 Then
            If IsManual Then Hint("没有新的公告。")
            Return
        End If
        '记录已读
        If Not IsManual Then
            Dim Ids As String = Settings.Get(Of String)("ServerNoticeRead")
            For Each Notice As ServerNotice In Selected
                If Not String.IsNullOrWhiteSpace(Notice.Id) Then Ids = If(Ids = "", "", Ids & "|") & Notice.Id
            Next
            Dim Parts As List(Of String) = Ids.Split("|"c).Where(Function(p) p <> "").ToList()
            If Parts.Count > 40 Then Ids = String.Join("|", Parts.Skip(Parts.Count - 40))
            Settings.Set("ServerNoticeRead", Ids)
        End If
        '显示
        For Each Notice As ServerNotice In Selected
            Dim Title As String = Notice.Title
            Dim Content As String = Notice.Content
            Dim Important As Boolean = Notice.IsImportant
            RunInUi(Sub() ServerNoticeShowOne(Title, Content, Important))
        Next
    End Sub

    Private Sub ServerNoticeShowOne(Title As String, Content As String, IsImportant As Boolean)
        If IsImportant Then
            MyMsgBox(Content, Title, "我知道了")
        Else
            Hint($"{Title}：{Content}", HintType.Blue)
        End If
    End Sub

    ''' <summary>
    ''' 解析公告字段，同时兼容数组与以 Id 为键的对象两种写法。
    ''' </summary>
    Private Function ServerNoticeParse(Token As JToken) As List(Of ServerNotice)
        Dim Result As New List(Of ServerNotice)
        If Token Is Nothing Then Return Result
        If TypeOf Token Is JArray Then
            For Each Item As JToken In DirectCast(Token, JArray)
                Dim Notice As ServerNotice = ServerNoticeParseOne(TryCast(Item, JObject), Nothing)
                If Notice IsNot Nothing Then Result.Add(Notice)
            Next
        ElseIf TypeOf Token Is JObject Then
            For Each PropertyItem As JProperty In DirectCast(Token, JObject).Properties()
                Dim Notice As ServerNotice = ServerNoticeParseOne(TryCast(PropertyItem.Value, JObject), PropertyItem.Name)
                If Notice IsNot Nothing Then Result.Add(Notice)
            Next
        End If
        Return Result
    End Function

    Private Function ServerNoticeParseOne(Item As JObject, DefaultId As String) As ServerNotice
        If Item Is Nothing Then Return Nothing
        Dim Notice As New ServerNotice With {
            .Id = If(Item("Id")?.ToString(), DefaultId),
            .Title = If(Item("Title")?.ToString(), "PCL Miao 公告"),
            .Content = If(Item("Content")?.ToString(), ""),
            .IsImportant = ServerNoticeIsImportant(Item)}
        Return Notice
    End Function

    Private Function ServerNoticeIsImportant(Item As JObject) As Boolean
        Dim Priority As String = Item("Priority")?.ToString()
        If String.IsNullOrWhiteSpace(Priority) Then
            Try
                Dim ImportantToken As JToken = Item("Important")
                Return ImportantToken IsNot Nothing AndAlso ImportantToken.ToObject(Of Boolean)()
            Catch ex As Exception
                Return False
            End Try
        End If
        Dim Normalized As String = Priority.Trim().ToLowerInvariant()
        Return Normalized = "important" OrElse Normalized = "critical"
    End Function

#End Region

#Region "更新"

    ''' <summary>
    ''' 获取指定版本类型的服务器更新信息；没有则返回 Nothing。
    ''' </summary>
    Friend Function ServerUpdateEntry(Optional TargetBuildType As BuildTypes = BuildTypes.Release) As JObject
        Return TryCast(ServerConfig?("Update")?(TargetBuildType.ToString()), JObject)
    End Function

    ''' <summary>
    ''' 读取更新信息中的版本号；格式有误时返回 -1。
    ''' </summary>
    Friend Function ServerUpdateVersion(Entry As JObject) As Integer
        Try
            Return CInt(Entry("VersionCode"))
        Catch ex As Exception
            Return -1
        End Try
    End Function

    ''' <summary>
    ''' 检查更新。IsManual 为 True 时强制刷新配置，并一定会给出结果提示。
    ''' </summary>
    Friend Sub ServerCheckUpdate(IsManual As Boolean)
        If IsManual Then
            If ServerBaseUrl = "" Then
                Hint("请先在 设置 → 更新与公告服务器 中填写服务器地址。", HintType.Red)
                Return
            End If
            Try
                ServerLoader.WaitForExit(IsForceRestart:=True)
            Catch ex As Exception
                Hint($"检查更新失败：{ex.Message}", HintType.Red)
                Return
            End Try
        ElseIf ServerConfig Is Nothing Then
            Return
        End If
        Dim Entry As JObject = ServerUpdateEntry(BuildType)
        If Entry Is Nothing Then
            If IsManual Then Hint("服务器没有发布适用于当前版本的更新信息。")
            Return
        End If
        Dim TargetVersion As Integer = ServerUpdateVersion(Entry)
        If TargetVersion < 0 Then
            If IsManual Then Hint("服务器更新信息缺少有效的 VersionCode。", HintType.Red)
            Return
        End If
        If TargetVersion <= VersionCode Then
            If IsManual Then Hint("当前已是最新版本！", HintType.Green)
            Return
        End If
        Dim Mandatory As Boolean = ServerUpdateBool(Entry, "Mandatory")
        Dim Mode As Integer = Settings.Get(Of Integer)("SystemSystemUpdate")
        If Not IsManual Then
            If Mode = 3 Then Return
            If Mode = 2 AndAlso Not Mandatory Then Return
        End If
        '询问
        Dim VersionName As String = If(Entry("VersionName")?.ToString(), TargetVersion.ToString())
        Dim ChangeLog As String = If(Entry("Changelog")?.ToString(), "（服务器未提供更新说明）")
        Dim Description As String =
            $"发现 PCL Miao 新版本：{VersionName}（{TargetVersion}）" & vbCrLf &
            $"当前版本：{VersionBaseName}（{VersionCode}）" & vbCrLf & vbCrLf & ChangeLog
        Dim DoUpdate As Boolean
        If Not IsManual AndAlso Mode = 0 AndAlso Not Mandatory Then
            DoUpdate = True
        Else
            DoUpdate = RunInUiWait(Function() MyMsgBox(Description, "发现新版本", "立即更新", "稍后") = 1)
        End If
        If Not DoUpdate Then Return
        '下载
        Hint("正在下载 PCL Miao 更新……")
        If Not ServerUpdateDownload(Entry) Then Return
        '重启
        Dim RestartNow As Integer = RunInUiWait(Function() MyMsgBox("更新已下载完成，是否立即重启 PCL Miao 以完成更新？", "更新完成", "立即重启", "稍后"))
        If RestartNow <> 1 Then
            Hint("更新将在下次启动 PCL Miao 时自动完成。", HintType.Green)
            Return
        End If
        UpdateRestart(True)
        FormMain.EndProgramForce(ProcessReturnValues.TaskDone)
    End Sub

    Private Function ServerUpdateBool(Entry As JObject, Key As String) As Boolean
        Try
            Dim Token As JToken = Entry(Key)
            Return Token IsNot Nothing AndAlso Token.ToObject(Of Boolean)()
        Catch ex As Exception
            Return False
        End Try
    End Function

    ''' <summary>
    ''' 下载更新文件并校验。成功后将文件记为待替换的更新。
    ''' </summary>
    Friend Function ServerUpdateDownload(Entry As JObject) As Boolean
        Dim Url As String = Entry("Url")?.ToString()
        If String.IsNullOrWhiteSpace(Url) Then
            Hint("服务器没有提供更新文件的下载地址。", HintType.Red)
            Return False
        End If
        Dim FileName As String = Entry("FileName")?.ToString()
        If String.IsNullOrWhiteSpace(FileName) Then FileName = $"PCL_Miao_{ServerUpdateVersion(Entry)}.exe"
        FileName = IO.Path.GetFileName(FileName)
        Dim Target As String = Paths.AppDataThenName & "Update\" & FileName
        Try
            DirectoryUtils.Create(PathUtils.RemoveLastPart(Target))
            FileUtils.Delete(Target)
            NetDownloadByLoader(Url, Target)
            Dim Expected As String = Entry("Sha256")?.ToString()
            If Not String.IsNullOrWhiteSpace(Expected) AndAlso Not String.Equals(GetFileSha256(Target), Expected.Trim(), StringComparison.OrdinalIgnoreCase) Then
                FileUtils.Delete(Target)
                Hint("更新文件校验失败（SHA-256 不匹配），请检查服务器上的文件是否完整。", HintType.Red)
                Return False
            End If
        Catch ex As Exception
            Logger.Warn(ex, "下载 PCL Miao 更新失败")
            Hint($"下载更新失败：{ex.Message}", HintType.Red)
            Return False
        End Try
        UpdatePendingFile = Target
        IsUpdateWaitingRestart = True
        Return True
    End Function

    Private Function GetFileSha256(FilePath As String) As String
        Using Stream As New IO.FileStream(FilePath, IO.FileMode.Open, IO.FileAccess.Read, IO.FileShare.Read)
            Using Sha As Security.Cryptography.SHA256 = Security.Cryptography.SHA256.Create()
                Return BitConverter.ToString(Sha.ComputeHash(Stream)).Replace("-", "").ToLowerInvariant()
            End Using
        End Using
    End Function

    ''' <summary>
    ''' 是否已有待替换的更新文件。
    ''' </summary>
    Friend IsUpdateWaitingRestart As Boolean = False

    ''' <summary>
    ''' 待替换的更新文件。由 ServerUpdateDownload 设置。
    ''' </summary>
    Friend UpdatePendingFile As String

    ''' <summary>
    ''' 启动更新替换脚本。脚本会等待当前进程退出后替换文件，并可自动重启。
    ''' 由于程序依赖同目录的 DLL，直接复制自身无法独立运行，因此这里使用系统自带的 cmd 批处理。
    ''' </summary>
    Public Sub UpdateRestart(TriggerRestartAndByEnd As Boolean)
        If Not IsUpdateWaitingRestart OrElse String.IsNullOrEmpty(UpdatePendingFile) Then Return
        IsUpdateWaitingRestart = False
        Try
            Dim HelperFolder As String = PathTemp & "UpdateHelper\"
            DirectoryUtils.Create(HelperFolder)
            Dim Script As String = HelperFolder & "PCLMiaoUpdate.bat"
            FileUtils.Delete(Script)
            Dim Lines As New List(Of String) From {
                "@echo off",
                "set n=0",
                ":copyretry",
                $"copy /y ""{UpdatePendingFile}"" ""{PathExe}"" >nul 2>nul",
                "if not errorlevel 1 goto copied",
                "set /a n+=1",
                "if %n% GEQ 120 goto failed",
                "timeout /t 1 /nobreak >nul",
                "goto copyretry",
                ":copied",
                $"del /f /q ""{UpdatePendingFile}"" >nul 2>nul"
            }
            If TriggerRestartAndByEnd Then Lines.Add($"start """" ""{PathExe}""")
            Lines.Add("goto end")
            Lines.Add(":failed")
            If TriggerRestartAndByEnd Then Lines.Add($"start """" ""{PathExe}""")
            Lines.Add(":end")
            Lines.Add("del /f /q ""%~f0"" >nul 2>nul")
            IO.File.WriteAllText(Script, String.Join(vbCrLf, Lines), System.Text.Encoding.Default)
            StartProcess(New ProcessStartInfo("cmd.exe", $"/c ""{Script}""") With {.UseShellExecute = False, .CreateNoWindow = True, .WorkingDirectory = Paths.Base})
            Logger.Info($"已启动更新替换脚本（完成后重启：{TriggerRestartAndByEnd}）")
        Catch ex As Exception
            Logger.Error(ex, "启动更新替换脚本失败", LogBehavior.Toast)
        End Try
    End Sub

    ''' <summary>
    ''' 由 --update 参数调用的更新替换流程：等待旧进程退出 → 替换文件 → 可选重启。
    ''' </summary>
    Public Sub UpdateReplace(ProcessId As Integer, OldFileName As String, NewFileName As String, TriggerRestart As Boolean)
        Try
            Logger.Info($"开始替换 PCL Miao 更新文件：{OldFileName} ← {NewFileName}（旧进程 {ProcessId}）")
            '等待旧进程退出
            Try
                Dim OldProcess As Process = Process.GetProcessById(ProcessId)
                OldProcess.WaitForExit(60000)
                OldProcess.Dispose()
            Catch ex As ArgumentException '进程已不存在
            Catch ex As Exception
                Logger.Warn(ex, "等待旧进程退出时出错")
            End Try
            '替换文件，失败时重试
            For Attempt As Integer = 1 To 30
                Try
                    If FileUtils.Exists(OldFileName) Then FileUtils.Delete(OldFileName)
                    FileUtils.Copy(NewFileName, OldFileName)
                    FileUtils.Delete(NewFileName)
                    Exit For
                Catch ex As Exception
                    If Attempt = 30 Then Throw
                    Thread.Sleep(500)
                End Try
            Next
            Logger.Info("更新文件替换完成")
            If TriggerRestart Then StartProcess(New ProcessStartInfo(OldFileName) With {.WorkingDirectory = Paths.Base})
        Catch ex As Exception
            Logger.Error(ex, "替换 PCL Miao 更新文件失败")
            If TriggerRestart AndAlso FileUtils.Exists(OldFileName) Then StartProcess(New ProcessStartInfo(OldFileName) With {.WorkingDirectory = Paths.Base})
        End Try
    End Sub

    ''' <summary>
    ''' 设置页“检查更新”按钮的入口。
    ''' </summary>
    Friend Sub UpdateCheckByButton()
        RunInNewThread(Sub() ServerCheckUpdate(True), "检查启动器更新")
    End Sub

    ''' <summary>
    ''' 下载指定版本类型的最新启动器安装包，并返回其本地路径。
    ''' </summary>
    Friend Function DownloadLatestPCL(TargetBuildType As BuildTypes, LoaderToSyncProgress As LoaderBase) As String
        ServerLoader.WaitForExit(Nothing, LoaderToSyncProgress)
        Dim Entry As JObject = ServerUpdateEntry(TargetBuildType)
        If Entry Is Nothing Then Throw New Exception($"服务器没有发布 {TargetBuildType} 版本的更新信息。")
        Dim Url As String = Entry("Url")?.ToString()
        If String.IsNullOrWhiteSpace(Url) Then Throw New Exception("服务器没有提供更新文件的下载地址。")
        Dim Target As String = Paths.AppDataThenName & $"UpdateBase.{TargetBuildType}.exe"
        DirectoryUtils.Create(Paths.AppDataThenName)
        FileUtils.Delete(Target)
        NetDownloadByLoader(Url, Target, LoaderToSyncProgress)
        Dim Expected As String = Entry("Sha256")?.ToString()
        If Not String.IsNullOrWhiteSpace(Expected) AndAlso Not String.Equals(GetFileSha256(Target), Expected.Trim(), StringComparison.OrdinalIgnoreCase) Then
            FileUtils.Delete(Target)
            Throw New Exception("更新文件校验失败（SHA-256 不匹配）。")
        End If
        Return Target
    End Function

    ''' <summary>
    ''' 从设置页“刷新配置”按钮触发的强制刷新。
    ''' </summary>
    Friend Sub ServerRefreshManual()
        If ServerBaseUrl = "" Then
            Hint("请先在 设置 → 更新与公告服务器 中填写服务器地址。", HintType.Red)
            Return
        End If
        RunInNewThread(
            Sub()
                Try
                    ServerLoader.WaitForExit(IsForceRestart:=True)
                    If ServerConfig Is Nothing Then
                        Hint("刷新服务器配置失败，请检查地址与网络。", HintType.Red)
                    Else
                        Hint("服务器配置已刷新。", HintType.Green)
                    End If
                Catch ex As Exception
                    Hint($"刷新服务器配置失败：{ex.Message}", HintType.Red)
                End Try
            End Sub, "刷新服务器配置")
    End Sub

#End Region

End Module
