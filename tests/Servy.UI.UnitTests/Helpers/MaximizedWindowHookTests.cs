using Servy.Testing;
using Servy.UI.Helpers;
using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using Xunit;

namespace Servy.UI.UnitTests.Helpers
{
    /// <summary>
    /// Covers <c>MaximizedWindowHook.WriteMinMaxInfo</c>, which fills the Win32 <c>MINMAXINFO</c> structure of a
    /// <c>WM_GETMINMAXINFO</c> message for both the Servy Desktop App and Servy Manager main windows (#8526). The structure is
    /// a native buffer of ten 32-bit integers: <c>ptReserved</c>, <c>ptMaxSize</c>, <c>ptMaxPosition</c>,
    /// <c>ptMinTrackSize</c> and <c>ptMaxTrackSize</c>, each an X and a Y.
    /// </summary>
    // LogCapture re-initializes the process-wide static Logger, so every class that uses it runs in one collection
    [Collection("StaticLogger")]
    public class MaximizedWindowHookTests
    {
        /// <summary>
        /// The number of 32-bit integers in a <c>MINMAXINFO</c> structure.
        /// </summary>
        private const int MinMaxInfoInts = 10;

        /// <summary>
        /// Allocates a native <c>MINMAXINFO</c> buffer whose integer at index <c>i</c> holds <c>9000 + i</c>, standing in
        /// for the values Windows writes before it sends the message.
        /// </summary>
        /// <returns>The pointer to the buffer, to be freed with <see cref="Marshal.FreeHGlobal(IntPtr)"/>.</returns>
        private static IntPtr AllocateMinMaxInfo()
        {
            var lParam = Marshal.AllocHGlobal(MinMaxInfoInts * sizeof(int));
            for (var i = 0; i < MinMaxInfoInts; i++)
            {
                Marshal.WriteInt32(lParam, i * sizeof(int), 9000 + i);
            }

            return lParam;
        }

        /// <summary>
        /// Reads the native <c>MINMAXINFO</c> buffer back as ten integers.
        /// </summary>
        /// <param name="lParam">The pointer to the buffer.</param>
        /// <returns>The ten integers of the buffer, in declaration order.</returns>
        private static int[] ReadMinMaxInfo(IntPtr lParam)
        {
            var values = new int[MinMaxInfoInts];
            Marshal.Copy(lParam, values, 0, MinMaxInfoInts);
            return values;
        }

        /// <summary>
        /// Sends a message to the window procedure of a window and waits for the result.
        /// </summary>
        /// <param name="hWnd">The handle of the window.</param>
        /// <param name="msg">The window message.</param>
        /// <param name="wParam">The first message parameter.</param>
        /// <param name="lParam">The second message parameter.</param>
        /// <returns>The result of the window procedure.</returns>
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [Fact]
        public void WriteMinMaxInfo_MinimumSizeAndNoMaxWidth_WritesMaximizedBoundsAndMinimumTrackSizeOnly()
        {
            // Arrange
            // Servy Manager: MinWidth 1000, MinHeight 500, no MaxWidth, 1920x1080 monitor at 150% with a 48-pixel taskbar at the bottom
            var lParam = AllocateMinMaxInfo();
            try
            {
                // Act
                var written = (bool)TestReflection.InvokeNonPublicStatic(
                    typeof(MaximizedWindowHook),
                    "WriteMinMaxInfo",
                    lParam,
                    new Int32Rect(0, 0, 1920, 1080),
                    new Int32Rect(0, 0, 1920, 1032),
                    1000.0,
                    500.0,
                    double.PositiveInfinity,
                    1.5,
                    1.5);

                // Assert
                Assert.True(written);
                Assert.Equal(
                    new[] { 9000, 9001, 1920, 1032, 0, 0, 1500, 750, 9008, 9009 },
                    ReadMinMaxInfo(lParam));
            }
            finally
            {
                Marshal.FreeHGlobal(lParam);
            }
        }

        [Fact]
        public void WriteMinMaxInfo_MaxWidthSet_CapsMaximumTrackWidthAtMaximizedWidth()
        {
            // Arrange
            // Fixed-width window like the Servy Desktop App (MinWidth = MaxWidth, here 840), MinHeight 480, 1920x1080 monitor at 125% with a 48-pixel taskbar at the top
            var lParam = AllocateMinMaxInfo();
            try
            {
                // Act
                var written = (bool)TestReflection.InvokeNonPublicStatic(
                    typeof(MaximizedWindowHook),
                    "WriteMinMaxInfo",
                    lParam,
                    new Int32Rect(0, 0, 1920, 1080),
                    new Int32Rect(0, 48, 1920, 1032),
                    840.0,
                    480.0,
                    840.0,
                    1.25,
                    1.25);

                // Assert
                Assert.True(written);
                Assert.Equal(
                    new[] { 9000, 9001, 1050, 1032, 0, 48, 1050, 600, 1050, 9009 },
                    ReadMinMaxInfo(lParam));
            }
            finally
            {
                Marshal.FreeHGlobal(lParam);
            }
        }

        [Fact]
        public void WriteMinMaxInfo_SecondaryMonitorWithTaskbarAtLeft_WritesPositionRelativeToThatMonitor()
        {
            // Arrange
            // A 2560x1440 monitor left of and below the primary one, with bars of 48 and 40 pixels at its left and top edge.
            // Both scales differ, so each minimum size shows which one it was multiplied with
            var lParam = AllocateMinMaxInfo();
            try
            {
                // Act
                var written = (bool)TestReflection.InvokeNonPublicStatic(
                    typeof(MaximizedWindowHook),
                    "WriteMinMaxInfo",
                    lParam,
                    new Int32Rect(-2560, 200, 2560, 1440),
                    new Int32Rect(-2512, 240, 2512, 1400),
                    1000.0,
                    500.0,
                    double.PositiveInfinity,
                    1.25,
                    1.5);

                // Assert
                Assert.True(written);
                Assert.Equal(
                    new[] { 9000, 9001, 2512, 1400, 48, 40, 1250, 750, 9008, 9009 },
                    ReadMinMaxInfo(lParam));
            }
            finally
            {
                Marshal.FreeHGlobal(lParam);
            }
        }

        [Theory]
        [InlineData(double.NaN)]
        [InlineData(0)]
        [InlineData(double.PositiveInfinity)]
        public void WriteMinMaxInfo_MinimumSizeNotAFinitePositiveNumber_LeavesMinimumTrackSize(double minSize)
        {
            // Arrange
            var lParam = AllocateMinMaxInfo();
            try
            {
                // Act
                var written = (bool)TestReflection.InvokeNonPublicStatic(
                    typeof(MaximizedWindowHook),
                    "WriteMinMaxInfo",
                    lParam,
                    new Int32Rect(0, 0, 1920, 1080),
                    new Int32Rect(0, 0, 1920, 1032),
                    minSize,
                    minSize,
                    double.PositiveInfinity,
                    1.0,
                    1.0);

                // Assert
                Assert.True(written);
                Assert.Equal(
                    new[] { 9000, 9001, 1920, 1032, 0, 0, 9006, 9007, 9008, 9009 },
                    ReadMinMaxInfo(lParam));
            }
            finally
            {
                Marshal.FreeHGlobal(lParam);
            }
        }

        [Fact]
        public void WriteMinMaxInfo_EmptyWorkArea_ReturnsFalseAndLeavesTheStructure()
        {
            // Arrange
            var lParam = AllocateMinMaxInfo();
            try
            {
                // Act
                var written = (bool)TestReflection.InvokeNonPublicStatic(
                    typeof(MaximizedWindowHook),
                    "WriteMinMaxInfo",
                    lParam,
                    new Int32Rect(0, 0, 1920, 1080),
                    new Int32Rect(0, 0, 0, 1032),
                    1000.0,
                    500.0,
                    840.0,
                    1.0,
                    1.0);

                // Assert
                Assert.False(written);
                Assert.Equal(
                    new[] { 9000, 9001, 9002, 9003, 9004, 9005, 9006, 9007, 9008, 9009 },
                    ReadMinMaxInfo(lParam));
            }
            finally
            {
                Marshal.FreeHGlobal(lParam);
            }
        }

        [Fact]
        public void Attach_NullWindow_ThrowsArgumentNullException()
        {
            // Arrange, Act & Assert
            var ex = Assert.Throws<ArgumentNullException>(() => MaximizedWindowHook.Attach(null));
            Assert.Equal("window", ex.ParamName);
        }

        [Fact]
        public void Attach_WindowWithoutSource_ReturnsNull()
        {
            Servy.Testing.Helper.RunOnSTA(() =>
            {
                // Arrange
                // A window that was never shown and has no handle, so it has no presentation source
                var window = new Window();

                // Act
                var hook = MaximizedWindowHook.Attach(window);

                // Assert
                Assert.Null(hook);
            });
        }

        [Fact]
        public void Attach_WindowWithSource_ReturnsHookOnThatSource_AndDisposeTwiceDetachesOnce()
        {
            Servy.Testing.Helper.RunOnSTA(() =>
            {
                // Arrange
                // PresentationSource.FromVisual only resolves once the window has been shown
                var window = new Window { ShowInTaskbar = false, ShowActivated = false };
                window.Show();
                var source = (HwndSource)PresentationSource.FromVisual(window);
                try
                {
                    // Act
                    var hook = MaximizedWindowHook.Attach(window);

                    // Assert
                    Assert.NotNull(hook);
                    Assert.Same(source, TestReflection.GetField<HwndSource>(hook, "_hwndSource"));

                    // Act
                    hook.Dispose();
                    hook.Dispose();

                    // Assert
                    Assert.Null(TestReflection.GetField<HwndSource>(hook, "_hwndSource"));
                }
                finally
                {
                    window.Close();
                }
            });
        }

        [Fact]
        public void Attach_WindowReceivesGetMinMaxInfo_FitsTheWindowUntilTheHookIsDisposed()
        {
            Servy.Testing.Helper.RunOnSTA(() =>
            {
                // Arrange
                var window = new Window { ShowInTaskbar = false, ShowActivated = false };
                window.Show();
                var hwnd = new WindowInteropHelper(window).Handle;
                Assert.True(MaximizedWindowHook.TryGetMonitorRects(hwnd, out var monitor, out var workArea));
                var attached = AllocateMinMaxInfo();
                var detached = AllocateMinMaxInfo();
                var hook = MaximizedWindowHook.Attach(window);
                try
                {
                    // Act
                    SendMessage(hwnd, 0x0024, IntPtr.Zero, attached);
                    hook.Dispose();
                    SendMessage(hwnd, 0x0024, IntPtr.Zero, detached);

                    // Assert
                    // Only ptMaxSize and ptMaxPosition are compared: WPF writes the tracking sizes itself once the hook is gone
                    Assert.Equal(
                        new[] { workArea.Width, workArea.Height, workArea.X - monitor.X, workArea.Y - monitor.Y },
                        ReadMinMaxInfo(attached).Skip(2).Take(4));
                    Assert.Equal(new[] { 9002, 9003, 9004, 9005 }, ReadMinMaxInfo(detached).Skip(2).Take(4));
                }
                finally
                {
                    hook.Dispose();
                    window.Close();
                    Marshal.FreeHGlobal(attached);
                    Marshal.FreeHGlobal(detached);
                }
            });
        }

        [Fact]
        public void TryGetMonitorRects_RealWindow_ReturnsWorkAreaInsideMonitor()
        {
            Servy.Testing.Helper.RunOnSTA(() =>
            {
                // Arrange
                var window = new Window { ShowInTaskbar = false, ShowActivated = false };
                var hwnd = new WindowInteropHelper(window).EnsureHandle();
                try
                {
                    // Act
                    var ok = MaximizedWindowHook.TryGetMonitorRects(hwnd, out var monitor, out var workArea);

                    // Assert
                    Assert.True(ok);
                    Assert.True(monitor.Width > 0 && monitor.Height > 0);
                    Assert.True(workArea.Width > 0 && workArea.Height > 0);
                    Assert.True(workArea.X >= monitor.X && workArea.Y >= monitor.Y);
                    Assert.True(workArea.X + workArea.Width <= monitor.X + monitor.Width);
                    Assert.True(workArea.Y + workArea.Height <= monitor.Y + monitor.Height);
                }
                finally
                {
                    window.Close();
                }
            });
        }

        [Fact]
        public void WindowProc_GetMinMaxInfo_WritesWorkAreaAndSetsHandled()
        {
            Servy.Testing.Helper.RunOnSTA(() =>
            {
                // Arrange
                // MinWidth/MinHeight 0 and MaxWidth infinite (the Window defaults), so only ptMaxSize and ptMaxPosition are written
                var window = new Window { ShowInTaskbar = false, ShowActivated = false };
                window.Show();
                var hwnd = new WindowInteropHelper(window).Handle;
                var hook = MaximizedWindowHook.Attach(window);
                Assert.True(MaximizedWindowHook.TryGetMonitorRects(hwnd, out var monitor, out var workArea));
                var expected = MaximizedWindowFitter.GetMaximizedBounds(
                    monitor.X,
                    monitor.Y,
                    workArea.X,
                    workArea.Y,
                    workArea.X + workArea.Width,
                    workArea.Y + workArea.Height,
                    window.MaxWidth,
                    1.0);
                Assert.NotNull(expected);
                var lParam = AllocateMinMaxInfo();
                try
                {
                    var args = new object[] { hwnd, 0x0024, IntPtr.Zero, lParam, false };

                    // Act
                    var result = (IntPtr)TestReflection.InvokeNonPublic(hook, "WindowProc", args);

                    // Assert
                    Assert.Equal(IntPtr.Zero, result);
                    Assert.True((bool)args[4]);
                    Assert.Equal(
                        new[] { 9000, 9001, expected.Value.Width, expected.Value.Height, expected.Value.X, expected.Value.Y, 9006, 9007, 9008, 9009 },
                        ReadMinMaxInfo(lParam));
                }
                finally
                {
                    Marshal.FreeHGlobal(lParam);
                    hook.Dispose();
                    window.Close();
                }
            });
        }

        [Fact]
        public void WindowProc_ApplyingTheBoundsThrows_LogsAWarningAndLeavesHandledAndStructure()
        {
            Servy.Testing.Helper.RunOnSTA(() =>
            {
                // Arrange
                // The window belongs to this STA thread, so its properties throw when they are read from another one
                var window = new Window { ShowInTaskbar = false, ShowActivated = false };
                window.Show();
                var hwnd = new WindowInteropHelper(window).Handle;
                var hook = MaximizedWindowHook.Attach(window);
                var lParam = AllocateMinMaxInfo();
                try
                {
                    var args = new object[] { hwnd, 0x0024, IntPtr.Zero, lParam, false };
                    object result = null;

                    // Act
                    string log = LogCapture.Run(() =>
                    {
                        result = Task.Run(() => TestReflection.InvokeNonPublic(hook, "WindowProc", args)).GetAwaiter().GetResult();
                    });

                    // Assert
                    Assert.Equal(IntPtr.Zero, (IntPtr)result);
                    Assert.False((bool)args[4]);
                    Assert.Equal(new[] { 9000, 9001, 9002, 9003, 9004, 9005, 9006, 9007, 9008, 9009 }, ReadMinMaxInfo(lParam));
                    Assert.Contains("Failed to fit the maximized window to the work area:", log);
                }
                finally
                {
                    Marshal.FreeHGlobal(lParam);
                    hook.Dispose();
                    window.Close();
                }
            });
        }

        [Theory]
        [InlineData(0x0005, true)]   // WM_SIZE: not the message the hook handles
        [InlineData(0x0024, false)]  // WM_GETMINMAXINFO with a null lParam
        public void WindowProc_OtherMessageOrNullLParam_LeavesHandledAndStructure(int msg, bool passBuffer)
        {
            Servy.Testing.Helper.RunOnSTA(() =>
            {
                // Arrange
                var window = new Window { ShowInTaskbar = false, ShowActivated = false };
                window.Show();
                var hwnd = new WindowInteropHelper(window).Handle;
                var hook = MaximizedWindowHook.Attach(window);
                var buffer = AllocateMinMaxInfo();
                try
                {
                    var args = new object[] { hwnd, msg, IntPtr.Zero, passBuffer ? buffer : IntPtr.Zero, false };

                    // Act
                    TestReflection.InvokeNonPublic(hook, "WindowProc", args);

                    // Assert
                    Assert.False((bool)args[4]);
                    Assert.Equal(new[] { 9000, 9001, 9002, 9003, 9004, 9005, 9006, 9007, 9008, 9009 }, ReadMinMaxInfo(buffer));
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                    hook.Dispose();
                    window.Close();
                }
            });
        }
    }
}
