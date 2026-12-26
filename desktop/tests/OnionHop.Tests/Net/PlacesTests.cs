using System.Net;
using OnionHop.Core.Net;

namespace OnionHop.Tests.Net;

/// <summary>Who still gets a connection when others have taken many.</summary>
public sealed class PlacesTests
{
    private static readonly IPAddress Phone = IPAddress.Parse("192.168.1.20");

    [Fact]
    public void One_device_cannot_take_the_places_of_the_others()
    {
        var places = new Places(Places.ForThisComputer);
        Take(places, Phone, Places.ForOneDevice);

        Assert.False(places.TryTake(IPAddress.Parse("192.168.1.20")));
        Assert.True(places.TryTake(IPAddress.Parse("192.168.1.21")));

        places.Free(Phone);
        Assert.True(places.TryTake(Phone));
    }

    [Fact]
    public void All_devices_together_leave_the_places_of_this_computer_alone()
    {
        var places = new Places(Places.ForThisComputer);
        for (var i = 0; i < Places.ForAllDevices; i++) Take(places, new IPAddress([10, 0, 0, (byte)(i / 100)]), 1);

        Assert.False(places.TryTake(Phone));
        Take(places, IPAddress.Loopback, Places.ForThisComputer);
        Assert.False(places.TryTake(IPAddress.Loopback));
    }

    [Fact]
    public void The_programs_here_leave_the_places_of_the_devices_alone()
    {
        var places = new Places(Places.ForThisComputer);
        Take(places, IPAddress.Loopback, Places.ForThisComputer);

        Take(places, Phone, Places.ForOneDevice);
    }

    private static void Take(Places places, IPAddress device, int count)
    {
        for (var i = 0; i < count; i++) Assert.True(places.TryTake(device));
    }
}
