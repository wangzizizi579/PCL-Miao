Public Class PageLinkMain

    '===============================
    '  对外契约（FormMain 依赖，名字与签名不能改）
    '===============================

    Public Enum LinkStates
        Waiting
        Loading
        Finished
        Failed
    End Enum

    ''' <summary>
    ''' 当前主状态。FormMain 的拖拽逻辑会读它。
    ''' </summary>
    Public Shared LinkState As LinkStates = LinkStates.Waiting

    '===============================
    '  内部状态
    '===============================

    Private Const POLL_ACTIVE_MS As Integer = 500
    Private Const POLL_IDLE_MS As Integer = 15000

    Private Shared ReadOnly PollWake As New System.Threading.AutoResetEvent(False)
    Private Shared Polling As Boolean = False
    Private Shared PollThread As Thread = Nothing
    Private Shared LastIndex As Integer = -1
    Private Shared CurrentState As TcState = Nothing
    Private Shared LastRoom As String = Nothing
    Private Shared AutoJoinCode As String = Nothing

    '===============================
    '  生命周期
    '===============================

    Private Sub PageInit() Handles Me.Loaded
        StartPolling()
        RefreshPanels()
    End Sub

    '每次进入页面都让轮询重新渲染一次当前状态
    Private Sub PageEnterSync() Handles Me.PageEnter
        LastIndex = -1
        RefreshPanels()
        PollWake.Set()
    End Sub

    Private Shared Sub StartPolling()
        If PollThread IsNot Nothing AndAlso PollThread.IsAlive Then Return
        Polling = True
        PollThread = New Thread(AddressOf PollLoop) With {.IsBackground = True, .Name = "TerracottaPoll"}
        PollThread.Start()
    End Sub

    ''' <summary>
    ''' 轮询 /state。陶瓦进程常驻，这里只做「状态快照 → 面板」的映射。
    ''' </summary>
    Private Shared Sub PollLoop()
        Dim FailCount As Integer = 0
        Do While Polling
            Try
                ModTerracotta.EnsureStarted()
                Dim Snapshot As TcState = ModTerracotta.GetState()
                FailCount = 0
                'index 未增大即为旧快照，必须丢弃，否则旧状态会覆盖新状态
                If Snapshot.Index > LastIndex Then
                    LastIndex = Snapshot.Index
                    CurrentState = Snapshot
                    ApplyState(Snapshot)
                End If
            Catch ex As Exception
                FailCount += 1
                Logger.Warn(ex, $"陶瓦联机轮询失败（第 {FailCount} 次）")
                If FailCount >= 5 Then
                    FailCount = 0
                    ModTerracotta.HttpPort = 0
                    RunInUi(
                    Sub()
                        LinkState = LinkStates.Failed
                        If FrmLinkMain IsNot Nothing Then FrmLinkMain.ShowFailed("无法连接到联机模块", ex)
                    End Sub)
                    Thread.Sleep(2000)
                    Continue Do
                End If
            End Try
            Dim DelayMs As Integer = If(LinkState = LinkStates.Waiting, POLL_IDLE_MS, POLL_ACTIVE_MS)
            PollWake.WaitOne(DelayMs)
        Loop
    End Sub

    ''' <summary>把一次状态快照映射到面板。</summary>
    Private Shared Sub ApplyState(S As TcState)
        RunInUi(
        Sub()
            Dim Page As PageLinkMain = FrmLinkMain
            If Page Is Nothing Then Return
            Select Case S.State
                Case "waiting"
                    LinkState = LinkStates.Waiting
                    LastRoom = Nothing
                    Page.ShowSelect()
                Case "host-scanning"
                    LinkState = LinkStates.Loading
                    Page.ShowLoading("正在扫描游戏端口", "请确认 Minecraft 已进入存档，并在暂停菜单选择了「对局域网开放」。")
                Case "host-starting"
                    LinkState = LinkStates.Loading
                    Page.ShowLoading("正在创建房间",
                        If(String.IsNullOrEmpty(S.Room), "正在生成房间码……", $"房间码 {S.Room}，正在连接公共节点……"))
                Case "host-ok"
                    LinkState = LinkStates.Finished
                    LastRoom = S.Room
                    Page.ShowFinished("已创建房间",
                        $"把房间码发给朋友：{S.Room}{vbCrLf}房间内 {S.Profiles.Count} 人。",
                        ShowCopy:=True, ShowDirect:=False, PlayerCount:=S.Profiles.Count)
                Case "guest-connecting"
                    LinkState = LinkStates.Loading
                    Page.ShowLoading("正在连接", "正在协商 P2P 通道……")
                Case "guest-starting"
                    LinkState = LinkStates.Loading
                    Page.ShowLoading("正在建立隧道", $"已连上房主，正在打洞（网络难度：{S.Difficulty}）……")
                Case "guest-ok"
                    LinkState = LinkStates.Finished
                    Page.ShowFinished("已加入房间",
                        "回到游戏 → 多人游戏，房间会自动出现在列表最下方。如果没出现，用下面的直连地址。",
                        ShowCopy:=False, ShowDirect:=True, DirectUrl:=S.Url, PlayerCount:=S.Profiles.Count)
                Case "exception"
                    LinkState = LinkStates.Failed
                    Page.ShowFailed(ExceptionText(S.ExceptionType), Nothing)
                    '异常态必须复位，否则后续 /state/scanning 会被静默忽略
                    ModTerracotta.CmdReset()
                    LastIndex = -1
            End Select
        End Sub)
    End Sub

    Private Shared Function ExceptionText(Type As Integer) As String
        Select Case Type
            Case 0 : Return "无法连接房主。房间可能已关闭，或双方网络不通。"
            Case 1 : Return "与房主的连接中断了。"
            Case 2 : Return "联机内核崩溃，请重试。"
            Case 3 : Return "房主的联机内核崩溃了。"
            Case 4 : Return "房主已退出存档，房间自动关闭。"
            Case 5 : Return "联机协议错误，请导出日志反馈给陶瓦开发者。"
            Case Else : Return "联机出现未知异常。"
        End Select
    End Function

    '===============================
    '  用户操作
    '===============================

    Private Sub CardCreate_Click() Handles PanSelectCreate.MouseLeftButtonUp
        If LinkState <> LinkStates.Waiting Then Return
        LinkState = LinkStates.Loading
        ShowLoading("正在启动联机模块", "第一次启动需要等待解压与连接公共节点……")
        RunInNewThread(
        Sub()
            Try
                ModTerracotta.EnsureStarted()
                ModTerracotta.CmdScanning(GetPlayerName())
                PollWake.Set()
            Catch ex As Exception
                RunInUi(
                Sub()
                    LinkState = LinkStates.Failed
                    ShowFailed("创建房间失败", ex)
                End Sub)
            End Try
        End Sub, "TerracottaCreate")
    End Sub

    Private Sub CardJoin_Click() Handles PanSelectJoin.MouseLeftButtonUp
        If LinkState <> LinkStates.Waiting Then Return
        Dim Code As String = MyMsgBoxInput("加入房间", "输入房主发给你的房间码。", HintText:="U/XXXX-XXXX-XXXX")
        If String.IsNullOrWhiteSpace(Code) Then Return
        JoinInternal(Code)
    End Sub

    Public Shared Sub JoinInternal(Code As String)
        Dim Fixed As String = FixCode(Code)
        Dim ErrorText As String = ValidateCodeFormat(Fixed)
        If ErrorText IsNot Nothing Then
            Hint(ErrorText, HintType.Red)
            Return
        End If
        LinkState = LinkStates.Loading
        If FrmLinkMain IsNot Nothing Then FrmLinkMain.ShowLoading("正在加入房间", "正在启动联机模块……")
        RunInNewThread(
        Sub()
            Try
                ModTerracotta.EnsureStarted()
                ModTerracotta.CmdGuesting(Fixed, GetPlayerName())
                PollWake.Set()
            Catch ex As Exception
                RunInUi(
                Sub()
                    LinkState = LinkStates.Failed
                    If FrmLinkMain IsNot Nothing Then FrmLinkMain.ShowFailed("加入房间失败", ex)
                End Sub)
            End Try
        End Sub, "TerracottaJoin")
    End Sub

    Private Sub BtnFinishExit_Click() Handles BtnFinishExit.Click
        RunInNewThread(
        Sub()
            ModTerracotta.CmdReset()
            LastIndex = -1
            CurrentState = Nothing
            LastRoom = Nothing
            RunInUi(
            Sub()
                LinkState = LinkStates.Waiting
                ShowSelect()
            End Sub)
            PollWake.Set()
        End Sub, "TerracottaExit")
    End Sub

    Private Sub BtnFinishCopy_Click() Handles BtnFinishCopy.Click
        If String.IsNullOrEmpty(LastRoom) Then Return
        ClipboardSet(LastRoom)
        Hint("房间码已复制", HintType.Green)
    End Sub

    Private Sub BtnRetry_Click() Handles BtnRetry.Click
        RunInNewThread(
        Sub()
            ModTerracotta.CmdReset()
            LastIndex = -1
            RunInUi(
            Sub()
                LinkState = LinkStates.Waiting
                ShowSelect()
            End Sub)
            PollWake.Set()
        End Sub, "TerracottaRetry")
    End Sub

    '===============================
    '  面板切换
    '===============================

    'Load.State 只有在 Loaded 之后才非空，这里统一挡一下
    Private Sub SetLoadState(NewState As MyLoading.MyLoadingState)
        Try
            Dim Trigger As ILoadingTrigger = Load.State
            If Trigger IsNot Nothing Then Trigger.LoadingState = NewState
        Catch ex As Exception
            Logger.Warn(ex, "设置加载环状态失败")
        End Try
    End Sub

    Private Sub RefreshPanels()
        Select Case LinkState
            Case LinkStates.Waiting
                ShowSelect()
            Case LinkStates.Loading
                PanSelect.Visibility = Visibility.Collapsed
                PanFinish.Visibility = Visibility.Collapsed
                PanLoad.Visibility = Visibility.Visible
                SetLoadState(MyLoading.MyLoadingState.Run)
                BtnRetry.Visibility = Visibility.Collapsed
            Case LinkStates.Failed
                PanSelect.Visibility = Visibility.Collapsed
                PanFinish.Visibility = Visibility.Collapsed
                PanLoad.Visibility = Visibility.Visible
                SetLoadState(MyLoading.MyLoadingState.Error)
                BtnRetry.Visibility = Visibility.Visible
            Case Else
                PanLoad.Visibility = Visibility.Collapsed
                PanSelect.Visibility = Visibility.Collapsed
                PanFinish.Visibility = Visibility.Visible
        End Select
    End Sub

    Private Sub ShowSelect()
        PanLoad.Visibility = Visibility.Collapsed
        PanFinish.Visibility = Visibility.Collapsed
        PanSelect.Visibility = Visibility.Visible
        SetLoadState(MyLoading.MyLoadingState.Stop)
    End Sub

    Private Sub ShowLoading(Title As String, Desc As String)
        PanSelect.Visibility = Visibility.Collapsed
        PanFinish.Visibility = Visibility.Collapsed
        PanLoad.Visibility = Visibility.Visible
        SetLoadState(MyLoading.MyLoadingState.Run)
        BtnRetry.Visibility = Visibility.Collapsed
        LabLoadTitle.Text = Title
        LabLoadDesc.Text = Desc
    End Sub

    Private Sub ShowFailed(Title As String, Ex As Exception)
        PanSelect.Visibility = Visibility.Collapsed
        PanFinish.Visibility = Visibility.Collapsed
        PanLoad.Visibility = Visibility.Visible
        SetLoadState(MyLoading.MyLoadingState.Error)
        BtnRetry.Visibility = Visibility.Visible
        LabLoadTitle.Text = Title
        LabLoadDesc.Text = If(Ex Is Nothing, "请点重试，或返回后重新创建房间。", Ex.GetDisplay(True))
        If Ex IsNot Nothing Then Logger.Warn(Ex, Title)
    End Sub

    Private Sub ShowFinished(Title As String, Desc As String, ShowCopy As Boolean, ShowDirect As Boolean,
                             Optional DirectUrl As String = Nothing, Optional PlayerCount As Integer = 1)
        PanLoad.Visibility = Visibility.Collapsed
        PanSelect.Visibility = Visibility.Collapsed
        PanFinish.Visibility = Visibility.Visible
        LabFinishTitle.Text = Title
        LabFinishDesc.Text = Desc
        BtnFinishCopy.Visibility = If(ShowCopy, Visibility.Visible, Visibility.Collapsed)
        LabFinishIp.Visibility = If(ShowDirect, Visibility.Visible, Visibility.Collapsed)
        LabFinishIp.Text = If(DirectUrl, "")
        LabFinishPlayer.Text = $"{PlayerCount} 人"
        BtnFinishExit.Text = If(ShowCopy, "关闭房间", "离开房间")
    End Sub

    '===============================
    '  对外契约（续）
    '===============================

    ''' <summary>校验房间码格式，返回错误文案；合法返回 Nothing。</summary>
    Public Shared Function ValidateCodeFormat(Code As String) As String
        If String.IsNullOrWhiteSpace(Code) Then Return "房间码为空"
        Dim Fixed As String = FixCode(Code)
        If Not Fixed.StartsWithF("U/") Then Return "房间码应以 U/ 开头，请向房主确认"
        If Fixed.Length < 10 Then Return "房间码长度不对，请向房主确认"
        Return Nothing
    End Function

    ''' <summary>清理输入：去空白、转大写、去掉复制时夹带的括号。</summary>
    Private Shared Function FixCode(Code As String) As String
        Dim R As String = Code.Trim().ToUpperInvariant()
        R = R.Between("【", "】").Between("[", "]")
        R = R.Replace(" ", "").Replace(vbCrLf, "")
        If Not R.StartsWithF("U/") AndAlso R.Length >= 8 Then R = "U/" & R
        Return R
    End Function

    ''' <summary>外部跳转调用：切到联机页并加入房间。</summary>
    Public Shared Sub Join(Code As String)
        If LinkState <> LinkStates.Waiting Then
            Hint("你已经在联机房间中了！", HintType.Red)
        ElseIf FrmMain.PageCurrent = FormMain.PageType.Link Then
            JoinInternal(Code)
        Else
            AutoJoinCode = Code
            FrmMain.PageChange(FormMain.PageType.Link, FormMain.PageSubType.LinkMain)
        End If
    End Sub

    '进入页面时自动尝试加入拖拽进来的房间码
    Private Sub PanSelectJoin_Loaded() Handles PanSelectJoin.Loaded
        If AutoJoinCode Is Nothing Then Return
        Dim Code As String = AutoJoinCode
        AutoJoinCode = Nothing
        If LinkState = LinkStates.Waiting Then JoinInternal(Code)
    End Sub

    ''' <summary>退出页面或关闭启动器前调用。返回 True 表示阻止了这次退出。</summary>
    Public Function TryExit(Silent As Boolean, Closing As Boolean) As Boolean
        If LinkState = LinkStates.Waiting Then Return False
        If Not Silent Then
            If MyMsgBox("正在联机中，确定要退出吗？", "退出联机", "退出", "取消") = 2 Then Return True
        End If
        ModTerracotta.CmdReset()
        LastIndex = -1
        CurrentState = Nothing
        LinkState = LinkStates.Waiting
        Return False
    End Function

    ''' <summary>显示名。陶瓦只把它用在成员列表里，不影响连接。</summary>
    Private Shared Function GetPlayerName() As String
        Try
            If Not String.IsNullOrWhiteSpace(Environment.UserName) Then Return Environment.UserName
        Catch ex As Exception
            Logger.Warn(ex, "获取玩家名失败")
        End Try
        Return "Player"
    End Function

End Class
