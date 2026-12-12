using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;

var checks = new List<string>();
void Check(bool valid, string name) { if (!valid) throw new Exception("FAILED: " + name); checks.Add(name); }
JsonElement Json(string value) => JsonDocument.Parse(value).RootElement.Clone();
var googleSource = new CalendarSource(Guid.NewGuid().ToString("N"), "Demo room", "google", "room@example.invalid", "Europe/Amsterdam", true);
var microsoftSource = googleSource with { Provider = "microsoft" };
var dst = CalendarIntegration.ParseGoogleEvent(Json("""{"status":"confirmed","summary":"Test","start":{"date":"2026-03-29"},"end":{"date":"2026-03-30"}}"""), googleSource, "Europe/Amsterdam")!;
Check(dst.AllDay && dst.End-dst.Start == TimeSpan.FromHours(23), "Google exclusive all-day end across spring DST");
var autumn = CalendarIntegration.ParseGoogleEvent(Json("""{"start":{"date":"2026-10-25"},"end":{"date":"2026-10-26"}}"""), googleSource, "Europe/Amsterdam")!;
Check(autumn.End-autumn.Start == TimeSpan.FromHours(25), "Google all-day autumn DST");
var privateEvent = CalendarIntegration.ParseGoogleEvent(Json("""{"summary":"Never expose this private title","visibility":"private","start":{"dateTime":"2026-12-12T12:00:00Z"},"end":{"dateTime":"2026-12-12T13:00:00Z"}}"""), googleSource, "UTC")!;
Check(privateEvent.Title == "Reserved" && privateEvent.IsPrivate, "Google private event always redacted");
var visibleEvent = CalendarIntegration.ParseMicrosoftEvent(Json("""{"subject":"Visible meeting","sensitivity":"normal","start":{"dateTime":"2026-12-12T12:00:00.0000000","timeZone":"UTC"},"end":{"dateTime":"2026-12-12T13:00:00.0000000","timeZone":"UTC"},"showAs":"free"}"""), microsoftSource)!;
Check(visibleEvent.Title == "Visible meeting" && !visibleEvent.Busy, "Graph UTC normalization and free status");
var tentative = CalendarIntegration.ParseMicrosoftEvent(Json("""{"subject":"Private","sensitivity":"confidential","start":{"dateTime":"2026-12-11T00:00:00","timeZone":"UTC"},"end":{"dateTime":"2026-12-14T00:00:00","timeZone":"UTC"},"showAs":"tentative","isAllDay":true}"""), microsoftSource)!;
Check(tentative.Title == "Reserved" && tentative.Busy && tentative.AllDay, "Graph confidential tentative multi-day event");
Check(CalendarIntegration.ParseMicrosoftEvent(Json("""{"isCancelled":true}"""), microsoftSource) is null, "Cancelled Graph event excluded");
Check(CalendarIntegration.ParseGoogleEvent(Json("""{"status":"cancelled"}"""), googleSource, "UTC") is null, "Cancelled Google recurrence exception excluded");
var invalidTime = false;
try { CalendarIntegration.ParseGoogleEvent(Json("""{"start":{"date":"2026-03-29"},"end":{"date":"2026-03-30"}}"""), googleSource, "not/a/zone"); } catch (CalendarProviderException) { invalidTime = true; }
Check(invalidTime, "Invalid all-day timezone fails closed");
var malformedPrivacy = false;
try { CalendarIntegration.ParseGoogleEvent(Json("""{"visibility":true,"start":{"dateTime":"2026-12-12T12:00:00Z"},"end":{"dateTime":"2026-12-12T13:00:00Z"}}"""), googleSource, "UTC"); } catch (CalendarProviderException) { malformedPrivacy = true; }
Check(malformedPrivacy, "Malformed privacy field cannot downgrade redaction");
var optionalNulls=CalendarIntegration.ParseGoogleEvent(Json("""{"status":null,"summary":null,"visibility":null,"transparency":null,"start":{"dateTime":"2026-12-12T12:00:00Z","timeZone":null},"end":{"dateTime":"2026-12-12T13:00:00Z","timeZone":null}}"""),googleSource,"UTC");
Check(optionalNulls is {Title:"Reserved",Busy:true}, "Missing and null optional string fields remain accepted");

var directory = Path.Combine(Path.GetTempPath(), "calendar-provider-state-" + Guid.NewGuid().ToString("N"));
var clock = new FakeClock(new DateTimeOffset(2026,12,12,12,0,0,TimeSpan.Zero));
var mock = new ProviderHandler(clock);
var protector = new EphemeralDataProtectionProvider().CreateProtector("qa-only");
using var client = new HttpClient(mock);
using var service = new CalendarIntegration(directory, client, protector, clock);
DefaultHttpContext Context()
{
 var context = new DefaultHttpContext(); context.Request.Scheme="http"; context.Request.Host=new HostString("localhost",5999); return context;
}
void Configure(string provider) => service.SaveConnection(provider,new("fixture-client-id","fixture-client-secret","organizations",$"http://localhost:5999/api/controller/calendars/oauth/{provider}/callback"),Context().Request);
async Task<bool> Authorize(string provider, bool cookie=true, bool expire=false)
{
 var start=Context(); var auth=service.BeginAuthorization(provider,start);
 var query=QueryHelpers.ParseQuery(new Uri(auth.AuthorizationUrl).Query);
 var finish=Context(); finish.Request.QueryString=QueryString.Create(new Dictionary<string,string?>{["state"]=query["state"],["code"]="fixture-auth-code"});
 if(cookie) finish.Request.Headers.Cookie=start.Response.Headers.SetCookie.ToString().Split(';')[0];
 if(expire) clock.Advance(TimeSpan.FromMinutes(11));
 var result=await service.CompleteAuthorizationAsync(provider,finish,default);
 if(result) {
  var challenge=WebEncoders.Base64UrlEncode(System.Security.Cryptography.SHA256.HashData(Encoding.ASCII.GetBytes(mock.LastVerifier!)));
  Check(challenge==query["code_challenge"],provider+" PKCE verifier matches S256 challenge");
  Check(!await service.CompleteAuthorizationAsync(provider,finish,default),provider+" OAuth state is single use");
 }
 return result;
}
Configure("google");
Check(!await Authorize("google",cookie:false) && mock.TokenRequests==0,"Cross-browser OAuth callback rejected before token exchange");
Check(!await Authorize("google",expire:true) && mock.TokenRequests==0,"Expired authorization state rejected");
Check(await Authorize("google"),"Google OAuth exchange succeeds against fixture");
var sourceA=service.SaveSource(null,new("Demo A","google","room-a@example.invalid","Europe/Amsterdam",false));
var sourceB=service.SaveSource(null,new("Demo B","google","room-b@example.invalid","Europe/Amsterdam",true));
mock.Mode="many";
var agenda=await service.GetAgendaAsync(sourceA.Id,default);
Check(agenda.Status=="ready" && agenda.Availability=="busy" && agenda.Events.Count==26,"More than20 events retain active busy event");
Check(agenda.Events.All(e=>e.Title=="Reserved"),"Meeting titles hidden by default");
var oldFetched=agenda.FetchedAt;clock.Advance(TimeSpan.FromSeconds(5));
var cached=await service.GetAgendaAsync(sourceA.Id,default);
Check(cached.ServerNow>agenda.ServerNow && cached.FetchedAt==oldFetched,"Cached response updates only server clock");
var metadata=JsonSerializer.Serialize(service.Overview(),JsonStateFile.Options);
var encrypted=File.ReadAllText(Path.Combine(directory,"calendar-integrations.protected"));
Check(!metadata.Contains("fixture-client-secret")&&!metadata.Contains("fixture-access-token")&&!metadata.Contains("fixture-refresh-token"),"Public metadata does not expose credentials");
Check(!encrypted.Contains("fixture-client-secret")&&!encrypted.Contains("fixture-access-token")&&!encrypted.Contains("fixture-refresh-token"),"State file encrypts all credentials");
clock.Advance(TimeSpan.FromHours(2));
var before=mock.TokenRequests;
await Task.WhenAll(service.GetAgendaAsync(sourceA.Id,default),service.GetAgendaAsync(sourceB.Id,default));
Check(mock.TokenRequests-before==1,"Concurrent sources share one refresh request");
mock.Mode="endless";service.SaveSource(sourceA.Id,new("Demo A","google","room-a@example.invalid","UTC",false));
var incomplete=await service.GetAgendaAsync(sourceA.Id,default);
Check(incomplete.Status=="error"&&incomplete.Availability=="unknown"&&incomplete.Events.Count==0,"Incomplete pagination cannot assert availability");
mock.Mode="googlebadpage";service.SaveSource(sourceA.Id,new("Google invalid page","google","room-a@example.invalid","UTC",false));
var malformedGooglePage=await service.GetAgendaAsync(sourceA.Id,default);
Check(malformedGooglePage.Status=="error"&&malformedGooglePage.Availability=="unknown","Non-string Google page token cannot assert completeness");
mock.Mode="googlenullpage";service.SaveSource(sourceA.Id,new("Google null page","google","room-a@example.invalid","UTC",false));
var nullGooglePage=await service.GetAgendaAsync(sourceA.Id,default);
Check(nullGooglePage.Status=="ready"&&nullGooglePage.Availability=="available","Null Google page token accepts a complete empty feed");
Configure("microsoft");Check(await Authorize("microsoft"),"Microsoft OAuth exchange succeeds against fixture");
var graph=service.SaveSource(null,new("Graph room","microsoft","room@example.invalid","UTC",true));
mock.Mode="attack";
var attack=await service.GetAgendaAsync(graph.Id,default);
Check(attack.Status=="error"&&mock.ForeignRequests==0,"Graph untrusted paging host rejected before request");
mock.Mode="pathattack";service.SaveSource(graph.Id,new("Graph path","microsoft","room@example.invalid","UTC",true));
var graphRequests=mock.GraphRequests;
var pathAttack=await service.GetAgendaAsync(graph.Id,default);
Check(pathAttack.Status=="error"&&mock.GraphRequests-graphRequests==1,"Graph paging cannot switch to another API resource");
mock.Mode="graphbadpage";service.SaveSource(graph.Id,new("Graph invalid page","microsoft","room@example.invalid","UTC",true));
var malformedGraphPage=await service.GetAgendaAsync(graph.Id,default);
Check(malformedGraphPage.Status=="error"&&malformedGraphPage.Availability=="unknown","Non-string Graph next link cannot assert completeness");
mock.Mode="graphnullpage";service.SaveSource(graph.Id,new("Graph null page","microsoft","room@example.invalid","UTC",true));
var nullGraphPage=await service.GetAgendaAsync(graph.Id,default);
Check(nullGraphPage.Status=="ready"&&nullGraphPage.Availability=="available","Null Graph next link accepts a complete empty feed");
mock.Mode="graph";service.SaveSource(graph.Id,new("Graph updated","microsoft","room@example.invalid","UTC",true));
var graphAgenda=await service.GetAgendaAsync(graph.Id,default);
Check(graphAgenda.Status=="ready"&&graphAgenda.Events.Count==2&&graphAgenda.Events.Any(e=>e.AllDay),"Graph expanded event window includes multi-day and normal occurrences");
mock.Mode="malformed";service.SaveSource(graph.Id,new("Graph invalid","microsoft","room@example.invalid","UTC",true));
var malformed=await service.GetAgendaAsync(graph.Id,default);
Check(malformed.Status=="error"&&malformed.Availability=="unknown","Malformed provider event fails closed");
service.Disconnect("google");
Check((await service.GetAgendaAsync(sourceA.Id,default)).Status=="disconnected","Disconnect clears cached events and tokens");
mock.TokenSeconds=1;Check(await Authorize("google"),"Short token lifetime accepted without extension");
clock.Advance(TimeSpan.FromSeconds(2));before=mock.TokenRequests;mock.Mode="many";
await service.GetAgendaAsync(sourceB.Id,default);
Check(mock.TokenRequests>before,"One-second token lifetime expires rather than becoming60 seconds");
mock.InvalidGrant=true;clock.Advance(TimeSpan.FromHours(2));
var invalidGrant=await service.GetAgendaAsync(sourceB.Id,default);
Check(invalidGrant.Status=="disconnected"&&(await service.GetAgendaAsync(sourceA.Id,default)).Events.Count==0,"Revoked refresh token clears provider cache and authorization");
mock.InvalidGrant=false;mock.TokenSeconds=3600;Check(await Authorize("google"),"Reconnect succeeds after revoked authorization");
DefaultHttpContext? renewedStart=null; CalendarAuthorization? renewedAuthorization=null;
mock.InvalidGrant=true; mock.DuringInvalidGrant=()=>{
 service.SaveConnection("google",new("fixture-new-client","fixture-new-secret",null,"http://localhost:5999/api/controller/calendars/oauth/google/callback"),Context().Request);
 renewedStart=Context();renewedAuthorization=service.BeginAuthorization("google",renewedStart);
};
clock.Advance(TimeSpan.FromHours(2));await service.GetAgendaAsync(sourceB.Id,default);mock.InvalidGrant=false;
var renewedQuery=QueryHelpers.ParseQuery(new Uri(renewedAuthorization!.AuthorizationUrl).Query);
var renewedFinish=Context();renewedFinish.Request.QueryString=QueryString.Create(new Dictionary<string,string?>{["state"]=renewedQuery["state"],["code"]="fixture-new-code"});
renewedFinish.Request.Headers.Cookie=renewedStart!.Response.Headers.SetCookie.ToString().Split(';')[0];
Check(await service.CompleteAuthorizationAsync("google",renewedFinish,default),"Stale failed refresh cannot cancel a newer account connection");
mock.TokenSeconds=0;Check(!await Authorize("google"),"Invalid zero token lifetime rejected");
mock.TokenSeconds=3600;mock.TokenLifetimeOverride="3600";
Check(!await Authorize("google"),"String token lifetime fails safely without throwing");
mock.TokenLifetimeOverride=null;
Check(service.DeleteSource(sourceB.Id)&&!service.HasSource(sourceB.Id),"Delete source removes binding");
using(var reload=new CalendarIntegration(directory,client,protector,clock)) Check(reload.HasSource(sourceA.Id),"Encrypted state reload preserves sources");
var badRedirect=false;
try{service.SaveConnection("google",new("client","secret",null,"https://foreign.example/api/controller/calendars/oauth/google/callback"),Context().Request);}catch(ArgumentException){badRedirect=true;}
Check(badRedirect,"Foreign callback recipient rejected");
if(OperatingSystem.IsWindows()) {
 var realDirectory=Path.Combine(Path.GetTempPath(),"calendar-dpapi-"+Guid.NewGuid().ToString("N"));
 using(var real=new CalendarIntegration(realDirectory))real.SaveConnection("google",new("fixture-client-id","fixture-dpapi-secret",null,"http://localhost:5999/api/controller/calendars/oauth/google/callback"),Context().Request);
 Check(!File.ReadAllText(Path.Combine(realDirectory,"calendar-integrations.protected")).Contains("fixture-dpapi-secret"),"Windows production credential file contains no plaintext secret");
 Check(Directory.GetFiles(Path.Combine(realDirectory,".calendar-keys"),"*.xml").Any(path=>File.ReadAllText(path).Contains("encryptedSecret")),"Windows DataProtection key is DPAPI encrypted");
 using var reloadedReal=new CalendarIntegration(realDirectory);
 Check(JsonSerializer.Serialize(reloadedReal.Overview(),JsonStateFile.Options).Contains("fixture-client-id"),"Windows DPAPI protected credentials reload");
}
Console.WriteLine(JsonSerializer.Serialize(new{passed=checks.Count,checks,stateDirectory=directory},new JsonSerializerOptions{WriteIndented=true}));

sealed class FakeClock(DateTimeOffset now):TimeProvider {public DateTimeOffset Now=now;public override DateTimeOffset GetUtcNow()=>Now;public void Advance(TimeSpan span)=>Now+=span;}
sealed class ProviderHandler(FakeClock clock):HttpMessageHandler
{
 public int TokenRequests,ForeignRequests,GraphRequests,TokenSeconds=3600;public bool InvalidGrant;public object? TokenLifetimeOverride;public Action? DuringInvalidGrant;public string? LastVerifier;public string Mode="many";
 protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
 {
  var uri=request.RequestUri!;
  object payload;
  if(uri.AbsolutePath.EndsWith("/token")){
   TokenRequests++;var form=QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync(ct));
   if(InvalidGrant&&form["grant_type"]=="refresh_token"){
    var action=DuringInvalidGrant;DuringInvalidGrant=null;action?.Invoke();
    return new(HttpStatusCode.BadRequest){Content=new StringContent("{\"error\":\"invalid_grant\"}",Encoding.UTF8,"application/json")};
   }
   if(form.TryGetValue("code_verifier",out var verifier))LastVerifier=verifier;
   payload=new{access_token="fixture-access-token-private",refresh_token="fixture-refresh-token-private",expires_in=TokenLifetimeOverride??(object)TokenSeconds,token_type="Bearer",scope=uri.Host=="login.microsoftonline.com"?"Calendars.Read.Shared":"https://www.googleapis.com/auth/calendar.events.readonly"};
  }else if(uri.Host is not("www.googleapis.com"or"graph.microsoft.com")){ForeignRequests++;throw new Exception("Foreign request");}
  else if(uri.Host=="graph.microsoft.com"){
   GraphRequests++;
   if(Mode=="attack")return Response("""{"value":[],"@odata.nextLink":"https://foreign.example/steal"}""");
   if(Mode=="pathattack")return Response("""{"value":[],"@odata.nextLink":"https://graph.microsoft.com/v1.0/me/messages"}""");
   if(Mode=="graphbadpage")return Response("""{"value":[],"@odata.nextLink":{"url":"invalid"}}""");
   if(Mode=="graphnullpage")return Response("""{"value":[],"@odata.nextLink":null}""");
   if(Mode=="malformed")return Response("""{"value":[{"subject":"bad","start":{}}]}""");
   payload=new{value=new object[]{new{subject="Public meeting",sensitivity="normal",start=new{dateTime=clock.Now.AddMinutes(-5).ToString("yyyy-MM-ddTHH:mm:ss"),timeZone="UTC"},end=new{dateTime=clock.Now.AddMinutes(30).ToString("yyyy-MM-ddTHH:mm:ss"),timeZone="UTC"},showAs="busy"},new{subject="Private all-day",sensitivity="private",start=new{dateTime=clock.Now.AddDays(-1).ToString("yyyy-MM-ddT00:00:00"),timeZone="UTC"},end=new{dateTime=clock.Now.AddDays(1).ToString("yyyy-MM-ddT00:00:00"),timeZone="UTC"},showAs="tentative",isAllDay=true},new{isCancelled=true}}};
  }else{
   if(Mode=="googlebadpage")return Response("""{"items":[],"nextPageToken":123}""");
   if(Mode=="googlenullpage")return Response("""{"items":[],"nextPageToken":null,"timeZone":null}""");
   var events=Enumerable.Range(0,26).Select(i=>new{status="confirmed",summary="Do not expose default title"+i,visibility="default",transparency=i==25?"opaque":"transparent",start=new{dateTime=clock.Now.AddMinutes(-40+i).ToString("O")},end=new{dateTime=clock.Now.AddMinutes(20).ToString("O")}}).ToArray();
   payload=Mode=="endless"?new{items=Array.Empty<object>(),nextPageToken="next"}:(object)new{items=events,timeZone="Europe/Amsterdam"};
  }
  return Response(JsonSerializer.Serialize(payload));
 }
 static HttpResponseMessage Response(string text)=>new(HttpStatusCode.OK){Content=new StringContent(text,Encoding.UTF8,"application/json")};
}
