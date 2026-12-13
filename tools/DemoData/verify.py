import sqlite3, pathlib, sys
from decimal import Decimal
root=pathlib.Path(sys.argv[1]); original=pathlib.Path(sys.argv[2]) if len(sys.argv)>2 else pathlib.Path('services')
def connection(base,service):
    file=base/(service+'-service')/(service+'.db')
    if not file.exists():file=base/(service+'.db')
    db=sqlite3.connect(file.resolve().as_uri()+'?mode=ro',uri=True);db.row_factory=sqlite3.Row;return db
for service in ['auth','room','contract','billing','commerce']:
    before=connection(original,service);after=connection(root,service)
    assert after.execute('pragma integrity_check').fetchone()[0]=='ok'
    assert not after.execute('pragma foreign_key_check').fetchall()
    tables=[r[0] for r in before.execute("select name from sqlite_master where type='table' and name not like 'sqlite_%' and name not like '__EF%'")]
    for table in tables:
        cols=[r[1] for r in before.execute('pragma table_info('+table+')')]
        if 'Id' not in cols:continue
        for row in before.execute('select * from '+table):
            found=after.execute('select '+','.join('"'+c+'"' for c in cols)+' from "'+table+'" where Id=?',(row['Id'],)).fetchone()
            assert found is not None and tuple(found)==tuple(row),(service,table,row['Id'],'existing row changed')
    before.close();after.close()
a=connection(root,'auth');r=connection(root,'room');c=connection(root,'contract');b=connection(root,'billing');co=connection(root,'commerce')
new=c.execute("select * from TenancyContracts where ContractCode like 'HD-DEMO-S2-%'").fetchall();assert len(new)==42
for agreement in new:
    tenant=c.execute('select * from TenantProfiles where Id=?',(agreement['TenantId'],)).fetchone()
    account=a.execute('select * from Users where Id=?',(tenant['UserId'],)).fetchone()
    unit=r.execute('select * from Rooms where Id=?',(agreement['RoomId'],)).fetchone()
    branch=r.execute('select * from Branches where Id=?',(unit['BranchId'],)).fetchone()
    assert branch['LandlordId']==tenant['LandlordId']==agreement['LandlordId']
    assert account['Role']=='TENANT'
    if agreement['Status']=='ACTIVE': assert unit['ActiveContractId']==agreement['Id'] and unit['Status']=='OCCUPIED' and account['IsActive']
    if agreement['Status']=='ENDED': assert not account['IsActive']
for inv in b.execute("select * from Invoices where InvoiceCode like 'INV-DM-%'"):
    total=sum(Decimal(str(inv[x])) for x in ['RoomCharge','ElectricityCharge','WaterCharge','ServiceCharge']);assert total==Decimal(str(inv['TotalAmount']))
    payments=b.execute('select Amount from Payments where InvoiceId=?',(inv['Id'],)).fetchall()
    assert sum((Decimal(str(p[0])) for p in payments),Decimal(0))==Decimal(str(inv['PaidAmount']))
demo_user_ids=[row[0] for row in a.execute("select Id from Users where Username glob 'demo.khach[0-9][0-9]'")]
for order in co.execute('select * from ServiceOrders where TenantUserId in ('+','.join('?' for _ in demo_user_ids)+')',demo_user_ids):
    assert Decimal(str(order['UnitPrice']))*order['Quantity']==Decimal(str(order['TotalAmount']))
    assert order['UnitCost'] is not None
print('PASS: 42 linked demo tenants, owner isolation, room occupancy, invoice/payment totals, cost snapshots, SQLite integrity, and all original rows preserved.')
