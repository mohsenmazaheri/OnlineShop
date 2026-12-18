using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using OnlineShop.Api.Security;

namespace OnlineShop.UnitTests.Api;

public sealed class RateLimitPartitionsTests
{
    private static DefaultHttpContext Request(string? remote, params (string Name, string Value)[] headers)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = remote is null ? null : IPAddress.Parse(remote);
        foreach (var (name, value) in headers)
            context.Request.Headers[name] = value;
        return context;
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("::1")]
    [InlineData("172.18.0.4")]
    [InlineData("10.1.2.3")]
    [InlineData("192.168.1.20")]
    [InlineData("::ffff:172.18.0.4")]
    [InlineData("fd00::4")]
    public void The_web_servers_own_requests_from_the_private_network_are_not_limited(string remote) =>
        Assert.Null(RateLimitPartitions.GlobalKey(Request(remote)));

    [Fact]
    public void A_visitor_forwarded_by_the_web_server_is_limited_by_its_own_address()
    {
        // After UseForwardedHeaders: the visitor's address is the remote address, the proxy's is in X-Original-For.
        var context = Request("203.0.113.7", ("X-Original-For", "172.18.0.5:41000"));

        Assert.Equal("203.0.113.7", RateLimitPartitions.GlobalKey(context));
    }

    [Fact]
    public void A_forwarded_header_that_was_not_applied_still_counts_against_the_sender()
    {
        // An untrusted sender's X-Forwarded-For stays in place; the request is limited by the sender's address.
        Assert.Equal("172.18.0.9", RateLimitPartitions.GlobalKey(Request("172.18.0.9", ("X-Forwarded-For", "1.2.3.4"))));
    }

    [Theory]
    [InlineData("203.0.113.7")]
    [InlineData("8.8.8.8")]
    [InlineData("172.32.0.1")]
    [InlineData("2001:db8::1")]
    public void A_client_on_the_internet_without_the_header_is_still_limited(string remote) =>
        Assert.Equal(IPAddress.Parse(remote).ToString(), RateLimitPartitions.GlobalKey(Request(remote)));

    [Fact]
    public void Without_a_remote_address_the_request_shares_the_unknown_partition() =>
        Assert.Equal("unknown", RateLimitPartitions.GlobalKey(Request(null)));

    [Theory]
    [InlineData("169.254.1.1", true)]
    [InlineData("172.15.255.255", false)]
    [InlineData("172.31.0.1", true)]
    [InlineData("192.169.0.1", false)]
    [InlineData("fe80::1", true)]
    public void Private_addresses_are_recognised(string address, bool expected) =>
        Assert.Equal(expected, RateLimitPartitions.IsPrivate(IPAddress.Parse(address)));

    [Fact]
    public void Account_actions_count_a_signed_in_user_by_account_and_anyone_else_by_address()
    {
        var anonymous = Request("203.0.113.7");
        Assert.Equal("ip:203.0.113.7", RateLimitPartitions.AuthKey(anonymous));

        var signedIn = Request("203.0.113.7");
        signedIn.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "user-1")], "Identity.Application"));
        Assert.Equal("user:user-1", RateLimitPartitions.AuthKey(signedIn));

        // Two customers behind one mobile-network address do not share an allowance.
        var other = Request("203.0.113.7");
        other.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "user-2")], "Identity.Application"));
        Assert.NotEqual(RateLimitPartitions.AuthKey(signedIn), RateLimitPartitions.AuthKey(other));

        // A claim without an authenticated identity is not trusted.
        var unauthenticated = Request(null);
        unauthenticated.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "user-1")]));
        Assert.Equal("ip:unknown", RateLimitPartitions.AuthKey(unauthenticated));
    }
}
