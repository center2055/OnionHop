using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Time.Testing;
using OnionHop.Core.TorControl;
using OnionHop.Tests.FakeTorTests;

namespace OnionHop.Tests.TorControl;

/// <summary>Against a server that answers what and when the test says.</summary>
public sealed class ControlConnectionTests : IAsyncLifetime
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly FakeTimeProvider _time = new();
    private ControlConnection _control = null!;
    private Socket _tor = null!;
    private StreamReader _heard = null!;

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _listener.Start();
        _control = await ControlConnection.OpenAsync(((IPEndPoint)_listener.LocalEndpoint).Port, _time, Cancel);
        _tor = await _listener.AcceptSocketAsync(Cancel);
        _heard = new StreamReader(new NetworkStream(_tor));
    }

    public async ValueTask DisposeAsync()
    {
        await _control.DisposeAsync();
        _tor.Dispose();
        _listener.Dispose();
    }

    [Fact]
    public async Task Questions_of_many_callers_get_their_own_answers()
    {
        var asked = Enumerable.Range(0, 50).Select(number => _control.AskAsync($"GETINFO {number}", Cancel)).ToList();
        for (var i = 0; i < 50; i++)
        {
            var number = (await HearAsync()).Split(' ')[1];
            await SayAsync($"650 STREAM {number} NEW\r\n250-answer={number}\r\n250 OK\r\n");
        }

        var answers = await Task.WhenAll(asked).WaitAsync(FakeTorLab.Patience, Cancel);
        Assert.Equal(Enumerable.Range(0, 50).Select(number => $"{number}"), answers.Select(answer => answer.Value("answer")));
        for (var i = 0; i < 50; i++) Assert.True((await _control.Events.ReadAsync(Cancel)).IsEvent);
    }

    [Fact]
    public async Task An_answer_in_pieces_is_put_together()
    {
        var asked = _control.AskAsync("GETINFO version", Cancel);
        foreach (var piece in new[] { "250-ver", "sion=0.4", ".9.18\r", "\n250 O", "K\r\n" })
        {
            await SayAsync(piece);
            await Task.Delay(1, Cancel);
        }

        Assert.Equal("0.4.9.18", (await asked.WaitAsync(FakeTorLab.Patience, Cancel)).Value("version"));
    }

    /// <summary>In 3.x the late answer went to the next question, and all after that were wrong.</summary>
    [Fact]
    public async Task A_late_answer_is_not_taken_for_that_of_the_next_question()
    {
        using var impatient = new CancellationTokenSource();
        var canceled = _control.AskAsync("GETINFO first", impatient.Token);
        var tooSlow = _control.AskAsync("GETINFO second", TimeSpan.FromSeconds(3), Cancel);
        var patient = _control.AskAsync("GETINFO third", TimeSpan.FromMinutes(1), Cancel);
        for (var i = 0; i < 3; i++) await HearAsync();

        await impatient.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => canceled);
        _time.Advance(TimeSpan.FromSeconds(3));
        var error = await Assert.ThrowsAsync<TimeoutException>(() => tooSlow);
        Assert.Contains("GETINFO", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("second", error.Message, StringComparison.Ordinal);

        await SayAsync("250 one\r\n250 two\r\n250 three\r\n");
        Assert.Equal("three", (await patient.WaitAsync(FakeTorLab.Patience, Cancel)).Text);
    }

    /// <summary>Then a stop must not wait forever either. How much the system takes before a write waits is different everywhere.</summary>
    [Fact]
    public async Task A_Tor_that_does_not_read_any_more_keeps_nobody_waiting()
    {
        var asked = Enumerable.Range(0, 4).Select(_ => _control.AskAsync(new string('x', 5_000_000), Cancel)).ToList();
        await Task.Delay(200, Cancel);
        asked.Add(_control.AskAsync("SIGNAL HALT", TimeSpan.FromSeconds(3), Cancel));
        _time.Advance(TimeSpan.FromSeconds(10));
        var errors = await Task.WhenAll(asked.Select(question => Record.ExceptionAsync(() => question).AsTask())).WaitAsync(FakeTorLab.Patience, Cancel);
        Assert.All(errors, error => Assert.IsType<TimeoutException>(error));
    }

    [Theory]
    [InlineData("")]
    [InlineData("250-half")]
    [InlineData("this is not Tor\r\n")]
    public async Task The_end_of_Tor_ends_every_question(string lastWords)
    {
        var asked = new[] { _control.AskAsync("GETINFO a", Cancel), _control.AskAsync("GETINFO b", Cancel) };
        for (var i = 0; i < 2; i++) await HearAsync();
        await SayAsync(lastWords);
        if (!lastWords.EndsWith('\n')) _tor.Close();

        foreach (var question in asked) await Assert.ThrowsAsync<IOException>(() => question.WaitAsync(FakeTorLab.Patience, Cancel));
        await Assert.ThrowsAsync<IOException>(() => _control.AskAsync("GETINFO c", Cancel));
        Assert.False(await _control.Events.WaitToReadAsync(Cancel).AsTask().WaitAsync(FakeTorLab.Patience, Cancel));
    }

    [Fact]
    public async Task A_second_command_cannot_hide_in_a_value()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _control.AskAsync("SETCONF Bridge=\"x\r\nSIGNAL HALT\"", Cancel));
    }

    [Fact]
    public async Task A_port_that_nobody_listens_on_is_an_IOException()
    {
        _listener.Stop();
        await Assert.ThrowsAsync<IOException>(() => ControlConnection.OpenAsync(FakeTorLab.FreePort(), _time, Cancel));
    }

    private async Task<string> HearAsync() => (await _heard.ReadLineAsync(Cancel).AsTask().WaitAsync(FakeTorLab.Patience, Cancel))!;

    private async Task SayAsync(string text) => await _tor.SendAsync(Encoding.ASCII.GetBytes(text), Cancel);
}
