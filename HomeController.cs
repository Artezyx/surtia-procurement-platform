using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

public partial class HomeController {
    [Authorize(Roles="Operador"),HttpPost,Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("access")]
    public async Task<IActionResult> Plan(string request,CancellationToken ct) {
        if (string.IsNullOrWhiteSpace(request) || request.Length>250) return Flash("Indica el material que necesitas reponer.");
        var catalog=await db.Items.AsNoTracking().Select(i=>new {i.Id,i.Sku,i.Name}).ToListAsync(ct);
        var exact=catalog.Where(i=>request.Contains(i.Sku,StringComparison.OrdinalIgnoreCase)).ToList();
        if(exact.Count>1) return Flash("Indica un solo material.");
        var sku=exact.SingleOrDefault()?.Sku;
        if(sku==null) {
            var result=await gateway.Ask("Selecciona un único SKU para reponer según la solicitud. Devuelve solo su código exacto del catálogo o NONE si hay ambigüedad. Nunca autorices ni envíes compras.",new {request,catalog},ct);
            sku=result?.Trim();
        }
        var match=catalog.SingleOrDefault(i=>i.Sku==sku);
        if(match==null) return Flash("No identifiqué un material único. Incluye el código SKU.");
        return await Propose(match.Id,ct);
    }
    public async Task<IActionResult> Index() => View(new Board(
        await db.Items.OrderBy(x=>x.Id).ToListAsync(),
        await db.Orders.Include(o=>o.Item).OrderByDescending(o=>o.Id).ToListAsync()));

    [HttpGet("/api/inventory")]
    public async Task<IActionResult> Inventory() => Ok(await db.Items.AsNoTracking().ToListAsync());

    [Authorize(Roles="Operador"),HttpPost]
    public async Task<IActionResult> Move(int id,int delta,string reason) {
        var item=await db.Items.FindAsync(id);
        if(item==null || delta is 0 or >100000 or < -100000 || item.Stock+delta is <0 or >1000000
            || string.IsNullOrWhiteSpace(reason) || reason.Length>100)
            return Flash("Movimiento inválido. Revisa cantidad, saldo y motivo.");
        if(await db.Orders.AnyAsync(o=>o.ItemId==id && o.Status==Stage.Pendiente))
            return Flash("Resuelve la propuesta pendiente antes de ajustar el saldo.");
        item.Stock+=delta;
        item.Revision++;
        return await Commit($"{item.Sku} · Ajuste {delta:+0;-0} · {reason}");
    }

    [Authorize(Roles="Operador"),HttpPost]
    public async Task<IActionResult> Propose(int id,CancellationToken ct) {
        var item=await db.Items.FindAsync(id);
        if(item==null || item.Suggested==0 || await db.Orders.AnyAsync(o=>o.ItemId==id &&
            o.Status!=Stage.Recibida && o.Status!=Stage.Rechazada,ct))
            return Flash("Sin faltante o con solicitud activa.");
        var summary=await gateway.Ask(
            "Explica en una frase el riesgo de abasto según consumo y plazo. No ordenes acciones ni cambies cantidades.",
            new {item.Sku,item.Stock,item.Daily,item.Days,item.Minimum,item.Suggested},ct);
        item.Revision++;
        db.Orders.Add(new Purchase {ItemId=id,Units=item.Suggested,Initial=item.Stock,
            Reason=summary==null ? $"Regla local · Faltan {item.Minimum-item.Stock} para el mínimo. Se añaden 7 días de consumo y se redondea al empaque de {item.Pack}."
            : "Comentario de IA · "+summary});
        return await Commit($"{item.Sku} · Propuesta de {item.Suggested} unidades");
    }

    [Authorize(Roles="Supervisor"),HttpPost]
    public async Task<IActionResult> Decide(int id,string decision,string note) {
        var order=await db.Orders.FindAsync(id);
        if(order?.Status!=Stage.Pendiente || decision is not ("yes" or "no")
            || string.IsNullOrWhiteSpace(note) || note.Length>180) return Flash("Decisión inválida o ya registrada.");
        order.Status=decision=="yes" ? Stage.Aprobada : Stage.Rechazada;
        order.Note=note;
        return await Commit($"Solicitud {id} · {order.Status} · {note}");
    }

    [Authorize(Roles="Supervisor"),HttpPost]
    public async Task<IActionResult> Send(int id,CancellationToken ct) {
        var order=await db.Orders.Include(x=>x.Item).SingleOrDefaultAsync(x=>x.Id==id,ct);
        if(order?.Status!=Stage.Aprobada) return Flash("Se requiere aprobación.");
        if(!await gateway.Deliver(order.Reference.ToString(), new {
            type="purchase.requested",order.Reference,order.Item.Sku,order.Units},ct))
            return Flash("Sin confirmación del ERP. La solicitud sigue aprobada y permite reintento.");
        order.Status=Stage.Enviada;
        return await Commit($"Solicitud {id} · Aceptada por el conector ERP");
    }

    [Authorize(Roles="Operador"),HttpPost]
    public async Task<IActionResult> Receive(int id) {
        var order=await db.Orders.Include(x=>x.Item).SingleOrDefaultAsync(x=>x.Id==id);
        if(order==null || !(order.Status==Stage.Enviada || (!gateway.Connected && order.Status==Stage.Aprobada))
            || order.Item.Stock+order.Units>1000000) return Flash("No se puede recibir esta solicitud.");
        order.Status=Stage.Recibida;
        order.Item.Stock+=order.Units;
        order.Item.Revision++;
        return await Commit($"Solicitud {id} · Entrada de {order.Units} · {order.Item.Sku}");
    }
}
