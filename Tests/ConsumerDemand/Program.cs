using ClientPlugin.Contracts;

var registry=new ConsumerDemandRegistry();
int checks=0;
void Check(bool value,string message){if(!value)throw new Exception(message);checks++;}
OwnedProducts Mask()=>registry.Capture(out _);
Check(Mask()==OwnedProducts.None,"empty host is idle");
registry.SetLegacyAssemblies(new[]{"OldPlugin","NewPlugin"});
Check(Mask()==OwnedProducts.Legacy,"unknown readers preserve legacy products without requesting optional mips");
registry.Set("new","NewPlugin",Array.Empty<string>());
Check(registry.Capture(out var holds)==OwnedProducts.Legacy && holds.SequenceEqual(new[]{"OldPlugin"}),"idle declaration affects only its own plugin");
Check(registry.Capture(out var cachedHolds)==OwnedProducts.Legacy && ReferenceEquals(holds,cachedHolds),"unchanged owner inventory reuses its immutable snapshot");
registry.Set("old","OldPlugin",Array.Empty<string>());
Check(Mask()==OwnedProducts.None && holds.SequenceEqual(new[]{"OldPlugin"}),"owner edits publish new holds without mutating an earlier snapshot");
registry.Set("new","NewPlugin",new[]{"HiZ","historyDepth"});
Check(Mask()==(OwnedProducts.HiZ|OwnedProducts.HistoryDepth|OwnedProducts.LinearDepth),"dependency closure");
var frozen=Mask();
registry.Set("new","NewPlugin",new[]{"velocity"});
Check(Mask()==OwnedProducts.Velocity && frozen==(OwnedProducts.HiZ|OwnedProducts.HistoryDepth|OwnedProducts.LinearDepth),"replacement and immutable snapshot");
registry.Set("second","NewPlugin",new[]{"reactiveMask"});
Check(Mask()==(OwnedProducts.Velocity|OwnedProducts.ReactiveMask),"owner union");
registry.Release("new","OldPlugin");
Check(Mask()==(OwnedProducts.Velocity|OwnedProducts.ReactiveMask),"cross-plugin release cannot remove an owner");
bool refused=false;try{registry.Set("new","OldPlugin",Array.Empty<string>());}catch(InvalidOperationException){refused=true;}
Check(refused,"cross-plugin replacement refused");
registry.Release("new","NewPlugin");
Check(Mask()==OwnedProducts.ReactiveMask,"releasing one owner preserves another");
registry.Release("second","NewPlugin");
Check(Mask()==OwnedProducts.Legacy,"removing the final declaration restores legacy compatibility");
registry.SetLegacyAssemblies(Array.Empty<string>());
Check(Mask()==OwnedProducts.None,"plugin inventory removal clears compatibility hold");
registry.Set("pending","FuturePlugin",new[]{"historyColor"});
Check(Mask()==OwnedProducts.HistoryColor,"pending renderer demand is retained without a device");
Parallel.For(0,1000,i=>{registry.Set("owner"+i,"Plugin"+i,new[]{"velocity"});registry.Capture(out _);registry.Release("owner"+i,"Plugin"+i);});
Check(Mask()==OwnedProducts.HistoryColor,"concurrent registration/frame snapshots preserve retained demand");
Console.WriteLine($"PASS {checks} consumer demand checks");
