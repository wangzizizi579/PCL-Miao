Public Class PageSetupLink

    Private Sub PageSetupLink_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded

        '重复加载部分
        PanBack.ScrollToHome()

        '非重复加载部分
        Static IsLoaded As Boolean = False
        If IsLoaded Then Return
        IsLoaded = True

        AniControlEnabled += 1
        Reload()
        AniControlEnabled -= 1

    End Sub

    ''' <summary>
    ''' 刷新页面上显示的陶瓦联机信息。
    ''' </summary>
    Public Sub Reload()
        LabFolder.Text = ModTerracotta.WorkFolder
        '引擎的 exe 在第一次联机时才会释放到工作目录
        If FileUtils.Exists(ModTerracotta.ExeFullPath) Then
            Try
                Dim Ver As String = FileVersionInfo.GetVersionInfo(ModTerracotta.ExeFullPath).FileVersion
                LabVersion.Text = If(String.IsNullOrWhiteSpace(Ver), "未知", Ver)
            Catch ex As Exception
                Logger.Warn(ex, "读取陶瓦联机版本失败喵~")
                LabVersion.Text = "读取失败"
            End Try
        Else
            LabVersion.Text = "尚未释放（首次进入联机页时自动释放）"
        End If
        '没有端口说明引擎还没被启动，此时不必去连它
        If ModTerracotta.HttpPort <= 0 Then
            LabState.Text = "未启动（进入联机页后会自动启动）"
            Return
        End If
        Try
            LabState.Text = DescribeState(ModTerracotta.GetState()) & $"，HTTP 端口 {ModTerracotta.HttpPort}"
        Catch ex As Exception
            LabState.Text = $"无法读取状态（HTTP 端口 {ModTerracotta.HttpPort}）：{ex.Message}"
        End Try
    End Sub

    ''' <summary>
    ''' 把陶瓦联机返回的状态翻译成人话。
    ''' </summary>
    Private Function DescribeState(Snapshot As TcState) As String
        Dim Desc As String
        Select Case Snapshot.State
            Case "waiting"
                Desc = "待机中，等待创建或加入房间"
            Case "host-scanning"
                Desc = "房主：正在准备世界"
            Case "host-ok"
                Desc = "房主：房间已开启"
                If Not String.IsNullOrWhiteSpace(Snapshot.Room) Then Desc &= $"，房间码 {Snapshot.Room}"
            Case "host-banned"
                Desc = "房主：房间已被封禁"
            Case "guest-connecting"
                Desc = "加入方：正在连接房间"
            Case "guest-ok"
                Desc = "加入方：已进入房间"
            Case Else
                Desc = If(String.IsNullOrWhiteSpace(Snapshot.State), "未知状态", Snapshot.State)
        End Select
        If Snapshot.Profiles.Count > 1 Then Desc &= $"，房间内 {Snapshot.Profiles.Count} 人"
        Return Desc
    End Function

    ''' <summary>
    ''' 重置联机状态。设置页的「初始化」也会调用这里。
    ''' </summary>
    Public Sub Reset()
        Try
            ModTerracotta.CmdReset()
            Logger.Info("已重置陶瓦联机状态")
            Hint("已重置陶瓦联机状态！", HintType.Green, False)
        Catch ex As Exception
            Logger.Error(ex, "重置陶瓦联机状态失败", LogBehavior.Alert)
        End Try
        Reload()
    End Sub

    Private Sub BtnFolder_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnFolder.Click
        Try
            DirectoryUtils.Create(ModTerracotta.WorkFolder)
            OpenExplorer(ModTerracotta.WorkFolder)
        Catch ex As Exception
            Logger.Error(ex, "打开陶瓦联机工作目录失败", LogBehavior.Alert)
        End Try
    End Sub

    Private Sub BtnLog_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnLog.Click
        Try
            Dim Content As String = ModTerracotta.FetchLog()
            If String.IsNullOrWhiteSpace(Content) Then
                Hint("陶瓦联机还没有启动，暂时没有日志。")
                Return
            End If
            DirectoryUtils.Create(ModTerracotta.WorkFolder)
            Dim Target As String = ModTerracotta.WorkFolder & "application.log"
            System.IO.File.WriteAllText(Target, Content, System.Text.Encoding.UTF8)
            OpenExplorer(Target)
        Catch ex As Exception
            Logger.Error(ex, "导出陶瓦联机日志失败", LogBehavior.Alert)
        End Try
    End Sub

    Private Sub BtnReset_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnReset.Click
        '只把状态推回待机，不杀掉已经建立的连接
        Try
            ModTerracotta.CmdReset()
            Hint("已让陶瓦联机回到待机状态。")
        Catch ex As Exception
            Logger.Error(ex, "重置陶瓦联机状态失败", LogBehavior.Alert)
        End Try
        Reload()
    End Sub

    Private Sub BtnRefresh_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnRefresh.Click
        Reload()
    End Sub

End Class
