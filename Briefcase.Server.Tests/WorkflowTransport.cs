using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Briefcase.Central;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Xunit;

public class WorkflowTransport
{
    [Fact]
    public async Task ClientRefusesUntrustedHttpsBeforeSendingCredentials()
    {
        using var key=RSA.Create(2048);
        var request=new CertificateRequest("CN=localhost",key,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
        var names=new SubjectAlternativeNameBuilder();
        names.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(names.Build());
        using var generated=request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5),DateTimeOffset.UtcNow.AddHours(1));
        // Schannel requires a key container. Disposal removes the temporary private key.
        using var certificate=X509CertificateLoader.LoadPkcs12(generated.Export(X509ContentType.Pfx),null,X509KeyStorageFlags.UserKeySet);
        var builder=WebApplication.CreateBuilder();
        builder.WebHost.ConfigureKestrel(options=>options.Listen(IPAddress.Loopback,0,listen=>listen.UseHttps(certificate)));
        await using var app=builder.Build();
        int received=0;
        app.MapPost("/login",()=>{Interlocked.Increment(ref received);return Results.BadRequest();});
        app.MapGet("/ready",()=>Results.NoContent());
        await app.StartAsync();
        var endpoint=new Uri(app.Urls.Single());
        using var client=new Workspace(endpoint,new string('A',64));
        var error=await Assert.ThrowsAsync<HttpRequestException>(()=>client.SignIn(new("example","fictional")));
        Assert.Equal(HttpRequestError.SecureConnectionError,error.HttpRequestError);
        Assert.Equal(0,received);
        // Only this test handler trusts the ephemeral test certificate. Never change Windows trust.
        using var handler=new HttpClientHandler{UseProxy=false};
        handler.ServerCertificateCustomValidationCallback=(_,cert,_,errors)=>
            errors==System.Net.Security.SslPolicyErrors.RemoteCertificateChainErrors && certificate.Equals(cert);
        using var probe=new HttpClient(handler);
        using var response=await probe.GetAsync(new Uri(endpoint,"ready"));
        Assert.Equal(HttpStatusCode.NoContent,response.StatusCode);
        await app.StopAsync();
    }
}
