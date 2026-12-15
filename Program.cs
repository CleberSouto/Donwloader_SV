using Microsoft.Web.WebView2.WinForms;
using System.Text.Json;
using System.Net;
using System.Net.Http.Headers;
using System.Diagnostics;

ApplicationConfiguration.Initialize();
Application.Run(new Explorer());
class Explorer : Form {
 readonly WebView2 web = new(){Dock=DockStyle.Fill};
 readonly TextBox urlBox = new(){Width=360,Text="https://screenvault.io/projects/"};
 bool browserReady;
 readonly ListView list = new(){Dock=DockStyle.Fill,View=View.Details,FullRowSelect=true,CheckBoxes=true};
 readonly ListBox queue = new(){Dock=DockStyle.Fill};
 readonly Label status = new(){Dock=DockStyle.Bottom,Height=28};
 readonly TextBox dest = new(){Width=350,Text=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Downloads","ScreenVault")};
 readonly NumericUpDown connections = new(){Minimum=1,Maximum=8,Value=8,Width=55};
 readonly CancellationTokenSource closing = new(); CancellationTokenSource? active;
 readonly HttpClient http = new(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false}){Timeout=Timeout.InfiniteTimeSpan};
 record Item(string Name,string Url,string Kind);
 readonly Queue<Item> pending=new(); bool busy;
 public Explorer(){Text="Encripta ScreenVault Explorer — versão experimental"; Width=1300;Height=850;
 var bar=new FlowLayoutPanel{Dock=DockStyle.Top,Height=76,AutoScroll=true,WrapContents=true};
 var addressBar=new FlowLayoutPanel{Dock=DockStyle.Top,Height=38,WrapContents=false};
 addressBar.Controls.Add(new Label{Text="ScreenVault:",AutoSize=true,Padding=new Padding(4,9,0,0)});
 urlBox.Width=660;addressBar.Controls.Add(urlBox);
 var go=new Button{Text="Abrir site / Login",AutoSize=true};
 go.Click+=(_,_)=>OpenSite();addressBar.Controls.Add(go);
 var login=new Button{Text="Fazer login",AutoSize=true};login.Click+=(_,_)=>{urlBox.Text="https://screenvault.io/login";OpenSite();};addressBar.Controls.Add(login);
 void Button(string name,Func<Task> action){var b=new Button{Text=name,AutoSize=true};b.Click+=async (_,_)=>{try{await action();}catch(Exception e){status.Text=e.Message;}};bar.Controls.Add(b);}
 Button("Projetos",async()=>{urlBox.Text="https://screenvault.io/projects/";OpenSite();await Task.CompletedTask;});
 Button("Voltar",async()=>{if(browserReady && web.CanGoBack)web.GoBack();await Task.CompletedTask;});
 Button("Atualizar lista",Scan); Button("Destino",async()=>{using var d=new FolderBrowserDialog();if(d.ShowDialog()==DialogResult.OK)dest.Text=d.SelectedPath;await Task.CompletedTask;});bar.Controls.Add(dest);bar.Controls.Add(connections);
 Button("Baixar selecionados",async()=>{foreach(ListViewItem r in list.CheckedItems)if(r.Tag is Item i && i.Kind=="Arquivo"){pending.Enqueue(i);queue.Items.Add(i.Name+" — aguardando");}await RunQueue();});
 Button("Cancelar atual",async()=>{active?.Cancel();await Task.CompletedTask;});
 list.Columns.Add("Nome",350);list.Columns.Add("Tipo",100);list.DoubleClick+=(_,_)=>{if(list.SelectedItems.Count>0 && list.SelectedItems[0].Tag is Item i && i.Kind!="Arquivo")web.CoreWebView2.Navigate(i.Url);};
 var split=new SplitContainer{Dock=DockStyle.Fill,SplitterDistance=600};split.Panel1.Controls.Add(web);var right=new SplitContainer{Dock=DockStyle.Fill,Orientation=Orientation.Horizontal,SplitterDistance=450};right.Panel1.Controls.Add(list);right.Panel2.Controls.Add(queue);split.Panel2.Controls.Add(right);Controls.Add(split);Controls.Add(bar);Controls.Add(addressBar);Controls.Add(status);
 status.Text="Inicializando navegador... Para entrar, use Abrir site / Login ou Fazer login.";
 Shown+=async(_,_)=>{try{await web.EnsureCoreWebView2Async(await Microsoft.Web.WebView2.Core.CoreWebView2Environment.CreateAsync(null,Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"EncriptaScreenVault","Browser")));browserReady=true;web.NavigationStarting+=(_,e)=>{urlBox.Text=e.Uri;status.Text="Abrindo: "+e.Uri;};web.NavigationCompleted+=async(_,e)=>{status.Text=e.IsSuccess?"Página carregada. Faça login no ScreenVault e clique em Atualizar lista.":"Falha ao abrir o site: "+e.WebErrorStatus;try{await Scan();}catch(Exception ex){status.Text="Erro ao analisar a página: "+ex.Message;}};OpenSite();}catch(Exception e){status.Text=e.Message;}};FormClosing+=(_,_)=>{closing.Cancel();active?.Cancel();};}
 void OpenSite(){if(!browserReady||web.CoreWebView2==null){status.Text="Navegador ainda não inicializado. Verifique o WebView2 Runtime.";return;}if(!Uri.TryCreate(urlBox.Text.Trim(),UriKind.Absolute,out var u)||u.Scheme!="https"||u.Host!="screenvault.io"){status.Text="Digite um endereço https://screenvault.io válido.";return;}web.CoreWebView2.Navigate(u.ToString());}
 async Task Scan(){if(web.CoreWebView2==null){status.Text="Navegador indisponível. Verifique WebView2 Runtime.";return;}if(web.Source?.Host!="screenvault.io"){status.Text="Entre em https://screenvault.io para listar os arquivos.";return;}
 var script="""
 (async()=>{let out=[];let add=(name,url,kind)=>{if(name&&url&&!out.some(x=>x.Url===url))out.push({Name:name,Url:url,Kind:kind});};
 for(let a of document.querySelectorAll('a[href]')){let u=new URL(a.href,location.href);if(u.origin!==location.origin)continue;let m=u.pathname.match(/^\/(?:api\/)?(projects|folders|documents)\/([^/]+)\/?$/);if(m)add(a.innerText.trim()||a.title||m[2],m[1]==='documents'?location.origin+'/api/documents/'+m[2]:u.href,m[1]==='documents'?'Arquivo':'Pasta');}
 if(location.pathname.replace(/\/$/,'')==='/projects'){try{let j=await (await fetch('/api/projects')).json();for(let p of (Array.isArray(j)?j:(j.projects||j.data||[])))add(p.title,location.origin+'/projects/'+p.id,'Projeto');}catch{}}
 return out;})()
 """;
 // WebView2 ExecuteScriptAsync does not await promises; bridge result via postMessage.
 var t=new TaskCompletionSource<string>(); EventHandler<Microsoft.Web.WebView2.Core.CoreWebView2WebMessageReceivedEventArgs> handler=(_,e)=>{if(e.Source?.StartsWith("https://screenvault.io/")==true)t.TrySetResult(e.WebMessageAsJson);};web.CoreWebView2.WebMessageReceived+=handler;
 try{await web.ExecuteScriptAsync(script+".then(x=>chrome.webview.postMessage(x))");var raw=await t.Task.WaitAsync(TimeSpan.FromSeconds(15));var items=JsonSerializer.Deserialize<List<Item>>(raw)??new();list.Items.Clear();foreach(var i in items){var r=new ListViewItem(i.Name){Tag=i};r.SubItems.Add(i.Kind);list.Items.Add(r);}status.Text=$"{items.Count} itens detectados. Se faltarem arquivos, use a navegação web e atualize a lista.";}finally{web.CoreWebView2.WebMessageReceived-=handler;}}
 async Task RunQueue(){if(busy)return;busy=true;try{while(pending.TryDequeue(out var i)){using var c=CancellationTokenSource.CreateLinkedTokenSource(closing.Token);active=c;try{await Download(i,c.Token);queue.Items.Add(i.Name+" — concluído");}catch(Exception e){queue.Items.Add(i.Name+" — "+e.Message);}finally{active=null;}}}finally{busy=false;}}
 async Task Download(Item i,CancellationToken ct){if(web.CoreWebView2==null)throw new InvalidOperationException("Faça login pelo navegador primeiro.");var cookies=await web.CoreWebView2.CookieManager.GetCookiesAsync("https://screenvault.io/");using var req=new HttpRequestMessage(HttpMethod.Get,i.Url);req.Headers.TryAddWithoutValidation("Cookie",string.Join("; ",cookies.Select(c=>c.Name+"="+c.Value)));using var r=await http.SendAsync(req,HttpCompletionOption.ResponseHeadersRead,ct);var uri=r.Headers.Location;if((int)r.StatusCode!=307||uri==null||uri.Scheme!="https"||!uri.Host.EndsWith(".backblazeb2.com"))throw new Exception("Redirecionamento de armazenamento não reconhecido");
 Directory.CreateDirectory(dest.Text);var name=string.Concat(i.Name.Select(ch=>Path.GetInvalidFileNameChars().Contains(ch)?'_':ch)).TrimEnd('.',' ');if(string.IsNullOrWhiteSpace(name))name="arquivo";var path=Path.Combine(dest.Text,name);if(File.Exists(path))throw new Exception("Arquivo já existe");
 using var probe=new HttpRequestMessage(HttpMethod.Get,uri);probe.Headers.Range=new RangeHeaderValue(0,0);using var pr=await http.SendAsync(probe,HttpCompletionOption.ResponseHeadersRead,ct);long size=pr.Content.Headers.ContentRange?.Length??0;if(pr.StatusCode!=HttpStatusCode.PartialContent||size<=0)throw new Exception("Servidor não confirmou HTTP 206; download segmentado não iniciado");
 int n=(int)Math.Min((long)connections.Value,size);var parts=Enumerable.Range(0,n).Select(k=>path+".part"+k).ToArray();long total=0;await Task.WhenAll(parts.Select(async(p,k)=>{long start=size*k/n,end=size*(k+1)/n-1;using var fs=new FileStream(p,FileMode.Create,FileAccess.Write,FileShare.None,65536,true);for(int attempt=0;fs.Length<end-start+1;attempt++){if(attempt>=10)throw new IOException("Limite de tentativas");try{using var q=new HttpRequestMessage(HttpMethod.Get,uri);q.Headers.Range=new RangeHeaderValue(start+fs.Length,end);using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);timeout.CancelAfter(TimeSpan.FromSeconds(60));using var resp=await http.SendAsync(q,HttpCompletionOption.ResponseHeadersRead,timeout.Token);if(resp.StatusCode!=HttpStatusCode.PartialContent||resp.Content.Headers.ContentRange?.From!=start+fs.Length||resp.Content.Headers.ContentRange?.To!=end)throw new IOException("Range inválido");using var stream=await resp.Content.ReadAsStreamAsync(timeout.Token);var buf=new byte[131072];while(true){timeout.CancelAfter(TimeSpan.FromSeconds(60));int read=await stream.ReadAsync(buf,timeout.Token);if(read==0)break;if(fs.Length+read>end-start+1)throw new IOException("Resposta maior que o segmento");await fs.WriteAsync(buf.AsMemory(0,read),ct);var done=Interlocked.Add(ref total,read);status.Text=$"{i.Name}: {done*100.0/size:F1}%";}}catch when(!ct.IsCancellationRequested){await Task.Delay(2000,ct);}}}));using(var output=new FileStream(path+".partial",FileMode.Create,FileAccess.Write)){foreach(var p in parts){using var input=File.OpenRead(p);await input.CopyToAsync(output,ct);}}File.Move(path+".partial",path);foreach(var p in parts)File.Delete(p);}
}
