using System.Diagnostics;
using OnCue.Core.Abstractions;
using OnCue.Core.Alarms;

namespace OnCue.Services;

/// <summary>
/// Shake: MAUI's accelerometer (Android + iOS, in g). Steps: Android's step detector (needs the physical-activity
/// permission on Android 10+), iOS CMPedometer (motion permission). Missing sensors make the mission fall back to Math.
/// </summary>
internal sealed class MauiMotionSensors : IMotionSensors
{
    public SensorAvailability Shake => Accelerometer.Default.IsSupported ? SensorAvailability.Available : SensorAvailability.Missing;

    public async Task<SensorAvailability> GetStepsAsync(bool request)
    {
#if ANDROID
        var manager = (Android.Hardware.SensorManager)Android.App.Application.Context.GetSystemService(Android.Content.Context.SensorService)!;
        if (manager.GetDefaultSensor(Android.Hardware.SensorType.StepDetector) is null)
        {
            return SensorAvailability.Missing;
        }

        if (!OperatingSystem.IsAndroidVersionAtLeast(29))
        {
            return SensorAvailability.Available;
        }

        var status = await Permissions.CheckStatusAsync<OnCue.ActivityRecognitionPermission>();
        if (status != PermissionStatus.Granted && request)
        {
            status = await MainThread.InvokeOnMainThreadAsync(Permissions.RequestAsync<OnCue.ActivityRecognitionPermission>);
        }

        return status == PermissionStatus.Granted ? SensorAvailability.Available : SensorAvailability.Denied;
#elif IOS
        if (!CoreMotion.CMPedometer.IsStepCountingAvailable)
        {
            return SensorAvailability.Missing;
        }

        var status = CoreMotion.CMPedometer.AuthorizationStatus;
        if (status == CoreMotion.CMAuthorizationStatus.NotDetermined && request)
        {
            // Asking happens on the first query; a zero-length query triggers the prompt.
            var tcs = new TaskCompletionSource();
            var pedometer = new CoreMotion.CMPedometer();
            pedometer.QueryPedometerData(Foundation.NSDate.Now.AddSeconds(-60), Foundation.NSDate.Now, (_, _) => tcs.TrySetResult());
            await tcs.Task;
            status = CoreMotion.CMPedometer.AuthorizationStatus;
        }

        return status switch
        {
            CoreMotion.CMAuthorizationStatus.Denied or CoreMotion.CMAuthorizationStatus.Restricted => SensorAvailability.Denied,
            _ => SensorAvailability.Available,
        };
#else
        await Task.CompletedTask;
        return SensorAvailability.Unsupported;
#endif
    }

    public IDisposable StartShake(Action<double, double, double, TimeSpan> onSample)
    {
        var clock = Stopwatch.StartNew();
        void Handler(object? sender, AccelerometerChangedEventArgs e) =>
            onSample(e.Reading.Acceleration.X, e.Reading.Acceleration.Y, e.Reading.Acceleration.Z, clock.Elapsed);

        Accelerometer.Default.ReadingChanged += Handler;
        if (!Accelerometer.Default.IsMonitoring)
        {
            Accelerometer.Default.Start(SensorSpeed.Game);
        }

        return new Stop(() =>
        {
            Accelerometer.Default.ReadingChanged -= Handler;
            if (Accelerometer.Default.IsMonitoring)
            {
                Accelerometer.Default.Stop();
            }
        });
    }

    public IDisposable StartSteps(Action<int> onSteps)
    {
#if ANDROID
        var manager = (Android.Hardware.SensorManager)Android.App.Application.Context.GetSystemService(Android.Content.Context.SensorService)!;
        var sensor = manager.GetDefaultSensor(Android.Hardware.SensorType.StepDetector);
        if (sensor is null)
        {
            return new Stop(() => { });
        }

        var listener = new StepListener(onSteps);
        manager.RegisterListener(listener, sensor, Android.Hardware.SensorDelay.Fastest);
        return new Stop(() => manager.UnregisterListener(listener));
#elif IOS
        var pedometer = new CoreMotion.CMPedometer();
        pedometer.StartPedometerUpdates(Foundation.NSDate.Now, (data, _) =>
        {
            if (data?.NumberOfSteps is { } steps)
            {
                onSteps(steps.Int32Value);
            }
        });
        return new Stop(pedometer.StopPedometerUpdates);
#else
        return new Stop(() => { });
#endif
    }

#if ANDROID
    private sealed class StepListener(Action<int> onSteps) : Java.Lang.Object, Android.Hardware.ISensorEventListener
    {
        private int _steps;

        public void OnAccuracyChanged(Android.Hardware.Sensor? sensor, Android.Hardware.SensorStatus accuracy)
        {
        }

        public void OnSensorChanged(Android.Hardware.SensorEvent? e)
        {
            if (e is not null)
            {
                onSteps(++_steps);
            }
        }
    }
#endif

    private sealed class Stop(Action stop) : IDisposable
    {
        private int _done;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) == 0)
            {
                stop();
            }
        }
    }
}
