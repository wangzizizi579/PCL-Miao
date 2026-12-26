Imports System.Windows.Media
Imports System.Windows.Media.Imaging

''' <summary>
''' 磨砂玻璃材质：半透明白霜渐变 + 细微颗粒 + 发丝高光边。
''' 全部基于 WPF 内置画刷，不使用像素着色器，软件渲染下同样可见。
''' </summary>
Public NotInheritable Class ModFrostedGlass

    Private Sub New()
    End Sub

    ''' <summary>霜面填充：上亮下略暗的半透明白，透出窗口背景。</summary>
    Public Shared ReadOnly Property FillBrush As Brush = CreateFill()

    Private Shared Function CreateFill() As Brush
        Dim Brush As New LinearGradientBrush With {
            .StartPoint = New Point(0, 0),
            .EndPoint = New Point(0, 1)
        }
        Brush.GradientStops.Add(New GradientStop(Color.FromArgb(168, 255, 255, 255), 0))
        Brush.GradientStops.Add(New GradientStop(Color.FromArgb(150, 255, 255, 255), 0.55))
        Brush.GradientStops.Add(New GradientStop(Color.FromArgb(132, 255, 255, 255), 1))
        Brush.Freeze()
        Return Brush
    End Function

    ''' <summary>发丝高光边：玻璃片的刃口。</summary>
    Public Shared ReadOnly Property EdgeBrush As Brush = CreateEdge()

    Private Shared Function CreateEdge() As Brush
        Dim Brush As New SolidColorBrush(Color.FromArgb(150, 255, 255, 255))
        Brush.Freeze()
        Return Brush
    End Function

    '颗粒素材缓存
    Private Shared _Grain As ImageSource

    ''' <summary>磨砂颗粒纹理（白点随机透明度，平铺）。</summary>
    Public Shared ReadOnly Property GrainBrush As Brush
        Get
            If _Grain Is Nothing Then _Grain = CreateGrain()
            Return New ImageBrush(_Grain) With {
                .TileMode = TileMode.Tile,
                .ViewportUnits = BrushMappingMode.Absolute,
                .Viewport = New Rect(0, 0, 128, 128),
                .Stretch = Stretch.None
            }
        End Get
    End Property

    Private Shared Function CreateGrain() As ImageSource
        Const Size As Integer = 128
        '固定种子，保证每次启动纹理一致
        Dim Rnd As New Random(20261223)
        Dim Stride = Size * 4
        Dim Pixels(Stride * Size - 1) As Byte
        For Y = 0 To Size - 1
            For X = 0 To Size - 1
                Dim I = Y * Stride + X * 4
                '暗色斑点：白色霜面上也能显出磨砂颗粒（白点会与霜面同色而完全不可见）
                Dim Deep = Rnd.Next(0, 91)
                Pixels(I) = CByte(Deep)
                Pixels(I + 1) = CByte(Deep)
                Pixels(I + 2) = CByte(Deep)
                Pixels(I + 3) = CByte(Rnd.Next(0, 256))
            Next
        Next
        '必须用非预乘格式：Pbgra32 要求颜色已乘以 alpha，否则整层不显示
        Dim Bitmap As BitmapSource = BitmapSource.Create(Size, Size, 96, 96, PixelFormats.Bgra32, Nothing, Pixels, Stride)
        Bitmap.Freeze()
        Return Bitmap
    End Function

    ''' <summary>
    ''' 生成一块覆盖在霜面之上的颗粒层。裁剪由调用方按自身圆角处理。
    ''' </summary>
    ''' <param name="Strength">颗粒强度（0~1），0.06 左右即为隐约质感。</param>
    Public Shared Function CreateGrainLayer(Strength As Double) As Border
        Return New Border With {
            .Background = GrainBrush,
            .Opacity = Math.Max(0, Math.Min(1, Strength)),
            .IsHitTestVisible = False,
            .SnapsToDevicePixels = False,
            .UseLayoutRounding = False
        }
    End Function

    ''' <summary>把元素裁剪到指定圆角的矩形内。</summary>
    Public Shared Sub ClipToRadius(Element As FrameworkElement, Radius As Double)
        If Element Is Nothing Then Return
        If Element.ActualWidth <= 0 OrElse Element.ActualHeight <= 0 Then Return
        Element.Clip = If(Radius > 0.5,
            New RectangleGeometry(New Rect(0, 0, Element.ActualWidth, Element.ActualHeight), Radius, Radius),
            Nothing)
    End Sub

End Class
