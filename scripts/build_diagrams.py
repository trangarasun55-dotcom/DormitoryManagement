"""Build the report's essential, monochrome diagrams.
Canvas width 1500 px is inserted at 6.45 in: 42 px type is about 13 pt.
"""
from PIL import Image, ImageDraw, ImageFont
from pathlib import Path
import math, textwrap
P = Path('docs/diagrams'); P.mkdir(parents=True, exist_ok=True)
W = 1500; FS = 42
REG = 'C:/Windows/Fonts/times.ttf'; BOLD = 'C:/Windows/Fonts/timesbd.ttf'
def canvas(h):
    im = Image.new('RGB', (W,h), 'white'); return im, ImageDraw.Draw(im)
def txt(d, xy, s, bold=False, anchor='mm'):
    d.multiline_text(xy, s, font=ImageFont.truetype(BOLD if bold else REG, FS), fill='black', anchor=anchor, align='center', spacing=13)
def box(d, rect, s, rounded=False):
    if rounded: d.rounded_rectangle(rect, 15, fill='white', outline='black', width=3)
    else: d.rectangle(rect, fill='white', outline='black', width=3)
    x1,y1,x2,y2=rect; font=ImageFont.truetype(REG,FS)
    lines=[]
    for raw in s.split('\n'):
        words=raw.split(); current=''
        for word in words:
            candidate=f'{current} {word}'.strip()
            if current and d.textbbox((0,0),candidate,font=font)[2] > (x2-x1-34):
                lines.append(current); current=word
            else: current=candidate
        lines.append(current)
    txt(d,((x1+x2)/2,(y1+y2)/2),'\n'.join(lines))
def arrow(d,a,b,label='',lp=None):
    d.line([a,b],fill='black',width=3)
    ang=math.atan2(b[1]-a[1],b[0]-a[0]); l=18
    d.polygon([b,(b[0]-l*math.cos(ang-.48),b[1]-l*math.sin(ang-.48)),(b[0]-l*math.cos(ang+.48),b[1]-l*math.sin(ang+.48))],fill='black')
    if label:
        xy=lp or ((a[0]+b[0])/2,(a[1]+b[1])/2-35)
        font=ImageFont.truetype(REG,FS)
        bounds=d.multiline_textbbox(xy,label,font=font,anchor='mm',align='center',spacing=13)
        pad=7
        d.rectangle((bounds[0]-pad,bounds[1]-pad,bounds[2]+pad,bounds[3]+pad),fill='white')
        d.multiline_text(xy,label,font=font,fill='black',anchor='mm',align='center',spacing=13)
def path(d,points):
    d.line(points, fill='black',width=3); arrow(d,points[-2],points[-1])
def save(im,name): im.save(P/name)
# Use cases: map the current student and admin capabilities from the UI/API.
im,d=canvas(1510); txt(d,(900,45),'Use case tổng quát',True)
d.rectangle((350,95,1480,1465),outline='black',width=3)
roles=[(140,485,'Sinh viên'),(140,1160,'Quản trị viên')]
for x,y,label in roles:
    d.ellipse((x-22,y-95,x+22,y-51),outline='black',width=3); d.line((x,y-51,x,y+20),fill='black',width=3); d.line((x-50,y-20,x+50,y-20),fill='black',width=3); d.line((x,y+20,x-42,y+75),fill='black',width=3); d.line((x,y+20,x+42,y+75),fill='black',width=3); txt(d,(x,y+115),label)
ucs=[('Đăng nhập',0),('Cập nhật hồ sơ cá nhân',0),('Nộp hồ sơ đăng ký',0),('Chọn phòng sau khi duyệt',0),('Xác nhận phòng đang giữ',0),('Xem lịch sử và thông báo',0),('Xem thông tin lưu trú',0),('Hủy hồ sơ PENDING',0),('Xét duyệt hồ sơ',1),('Quản lý sinh viên',1),('Quản lý tài khoản',1),('Quản lý tòa nhà và phòng',1),('Theo dõi sức chứa và giữ chỗ',1),('Xem hoạt động, đối soát',1),('Kiểm tra tình trạng dịch vụ',1)]
for i,(label,role) in enumerate(ucs):
    y=150+i*91;d.line((205,roles[role][1],600,y),fill='black',width=3);d.ellipse((600,y-40,1400,y+40),fill='white',outline='black',width=3);txt(d,(1000,y),label)
save(im,'01-usecase.png')
# Service boundaries, direct UI calls, orchestration calls, and owned persistence.
im,d=canvas(1350); txt(d,(750,45),'Kiến trúc triển khai và hợp đồng giữa các dịch vụ',True)
box(d,(520,105,980,245),'Web UI\n:3000')
box(d,(25,430,475,625),'Student Service\n:5001')
box(d,(525,430,975,625),'Registration Service\n:5003')
box(d,(1025,430,1475,625),'Dormitory Service\n:5002')
# UI invokes each public service API; there is no API gateway in the implementation.
d.line([(750,245),(750,320)],fill='black',width=3);d.line([(250,320),(1250,320)],fill='black',width=3)
for x in [250,750,1250]: arrow(d,(x,320),(x,430))
# Registration orchestrates business calls; labels distinguish the eligibility query from reservation mutations.
arrow(d,(525,535),(475,535))
arrow(d,(975,535),(1025,535))
box(d,(25,870,475,1050),'Student data\nStudents\nUserAccounts')
box(d,(525,870,975,1050),'Registration data\nRegistration · History\nIdempotency · Saga')
box(d,(1025,870,1475,1050),'Dormitory data\nBuildings · Rooms\nReservations')
for x in [250,750,1250]: arrow(d,(x,625),(x,870))
txt(d,(750,1110),'(1) UI gọi API; (2) Registration gọi Student /eligibility.',False)
txt(d,(750,1165),'(3) Registration gọi Dormitory /reserve, /confirm, /release.',False)
txt(d,(750,1220),'Ba database MySQL riêng; bảng lưu RecordKey (PK), DataJson (JSON).',False)
save(im,'02-architecture.png')
# Function hierarchy: exactly level 0 (the system) and its level-1 functions.
im,d=canvas(1240);txt(d,(750,40),'Phân cấp chức năng cấp 0 và cấp 1',True)
box(d,(465,115,1035,245),'0. Quản lý ký túc xá HAU')
centers=[250,750,1250]
for x in centers: path(d,[(750,245),(750,315),(x,315),(x,390)])
modules=[(35,465,'1. Sinh viên, tài khoản','Đăng nhập\nHồ sơ / điều kiện\nQuản lý sinh viên\nQuản lý tài khoản'),(535,965,'2. Quản lý chỗ ở','Tòa / tầng / phòng\nSức chứa\nGiữ / xác nhận chỗ\nTrả chỗ / hết hạn'),(1035,1465,'3. Đăng ký lưu trú','Nộp đơn\nDuyệt / từ chối\nChọn phòng\nHủy / lịch sử\nĐối soát')]
for x1,x2,name,body in modules:
    box(d,(x1,390,x2,525),name)
    d.rounded_rectangle((x1,585,x2,1060),15,fill='white',outline='black',width=3)
    txt(d,((x1+x2)/2,815),body)
    arrow(d,((x1+x2)//2,525),((x1+x2)//2,585))
txt(d,(750,1150),'Cấp 0: toàn hệ thống. Các nhánh 1–3: chức năng cấp 1.')
save(im,'03-function-tree.png')
# ER/EER is logical: each bounded service owns its records; cross-service IDs are API references.
im,d=canvas(1530);txt(d,(750,40),'Mô hình ER logic theo miền dịch vụ',True)
for x1,x2,name in [(10,490,'Student Service'),(505,995,'Dormitory Service'),(1010,1490,'Registration Service')]:
    d.rectangle((x1,110,x2,1325),outline='black',width=3);txt(d,((x1+x2)//2,155),name,True)
box(d,(45,255,455,425),'Students\nPK StudentId')
box(d,(45,770,455,945),'UserAccounts\nPK AccountId\nStudentId (nullable)')
arrow(d,(250,425),(250,770));txt(d,(345,600),'1 : N')
box(d,(550,215,950,370),'Buildings\nPK BuildingId')
box(d,(550,515,950,690),'Rooms\nPK RoomId\nBuildingId (ref)')
box(d,(550,930,950,1125),'Reservations\nPK ReservationId\nUQ RequestId\nRoomId / StudentId')
arrow(d,(750,370),(750,515));txt(d,(845,450),'1 : N')
arrow(d,(750,690),(750,930));txt(d,(845,810),'1 : N')
box(d,(1025,220,1475,435),'Registration\nPK RegistrationId\nStudentId / RoomId / RequestId')
box(d,(1025,480,1475,650),'History\nPK HistoryId\nRegId / actor / status / reason')
box(d,(1025,695,1475,865),'Idempotency\nPK Key\nRegId / RequestHash')
box(d,(1025,910,1475,1125),'SagaJournal\nPK OperationId\nRegId / RequestId\nAction / State')
# One Registration can produce multiple history, replay keys, and saga operations.
d.line([(1475,327),(1480,327),(1480,1017)],fill='black',width=3)
for y in [565,780,1017]:
    arrow(d,(1480,y),(1475,y))

txt(d,(750,1345),'Một đăng ký có nhiều History, khóa idempotency và bước Saga.',False)
txt(d,(750,1400),'StudentId / RoomId liên dịch vụ là tham chiếu API, không phải FK SQL.',False)
txt(d,(750,1455),'MySQL lưu bản ghi JSON trong các bảng riêng của từng dịch vụ.',False)
save(im,'04-erd.png')
# Sequence diagrams accept four or five participants, including the durable store.
def sequence(name,actors,steps):
    step=190
    h=250+len(steps)*step;im,d=canvas(h);xs=([180,560,940,1320] if len(actors)==4 else [120,435,750,1065,1380])
    bw=340 if len(actors)==4 else 280
    for x,s in zip(xs,actors):d.line((x,150,x,h-35),fill='black',width=3)
    for x,s in zip(xs,actors):box(d,(x-bw/2,30,x+bw/2,150),s)
    for i,(src,dst,label) in enumerate(steps):
        y=270+i*step;a,b=xs[src],xs[dst]
        if src==dst:
            path(d,[(a,y-15),(a+100,y-15),(a+100,y+20),(a,y+20)]);txt(d,(a-160,y-45),label)
        else:
            labelx=(a+b)/2
            arrow(d,(a,y),(b,y),label,(labelx,y-75))
    save(im,name)
sequence('05-seq-create.png',['Web UI\nStudent / Admin','Registration','Student','Registration Store'],[(0,1,'POST registration\n+ Key'),(1,2,'GET eligibility'),(2,1,'eligible'),(1,3,'Lưu PENDING\nHistory + key'),(1,0,'201 PENDING'),(0,1,'PUT approve'),(1,3,'Lưu APPROVED\nHistory'),(1,0,'200 APPROVED')])
sequence('06-seq-select.png',['Student UI','Registration','Student','Dormitory','Registration Store'],[(0,1,'PUT select-room\nIdem-Key'),(1,4,'Lưu Saga\nPREPARED'),(1,2,'GET eligibility'),(2,1,'eligible'),(1,3,'POST /reserve\nRequestId\nX-Service-Key'),(3,1,'201 HELD\nexpiresAt'),(1,4,'Lưu ROOM_HELD\nHistory + key'),(1,0,'200 ROOM_HELD')])
sequence('07-seq-confirm.png',['Student UI','Registration','Dormitory','Registration Store'],[(0,1,'PUT confirm-room'),(1,3,'Lưu Saga\nPREPARED'),(1,2,'POST /confirm\nRequestId\nX-Service-Key'),(2,1,'200 CONFIRMED'),(1,3,'Lưu ALLOCATED\nHistory + Saga'),(1,0,'200 ALLOCATED')])
# Activity: compact main flow plus two decision branches.
im,d=canvas(1750);txt(d,(750,45),'Hoạt động từ nộp hồ sơ đến nhận phòng',True)
main=[(120,260,'Sinh viên gửi hồ sơ, chưa chọn phòng'),(360,500,'Registration kiểm tra qua Student;\nlưu hồ sơ PENDING'),(600,740,'Quản trị xét duyệt hồ sơ'),(920,1060,'Sinh viên chọn phòng sau APPROVED'),(1250,1390,'Dormitory giữ chỗ; hồ sơ ROOM_HELD'),(1510,1650,'Sinh viên xác nhận; hồ sơ ALLOCATED')]
for y1,y2,s in main:box(d,(380,y1,1120,y2),s,True)
for i in [0,1]:arrow(d,(750,main[i][1]),(750,main[i+1][0]))
d.polygon([(750,780),(970,820),(750,870),(530,820)],fill='white',outline='black',width=3);txt(d,(750,820),'Duyệt?');arrow(d,(750,740),(750,780));arrow(d,(750,870),(750,920),'Có',(820,895));box(d,(20,770,380,870),'REJECTED');arrow(d,(530,820),(380,820),'Không',(450,770))
d.polygon([(750,1100),(970,1145),(750,1200),(530,1145)],fill='white',outline='black',width=3);txt(d,(750,1145),'Còn chỗ?');arrow(d,(750,1060),(750,1100));arrow(d,(750,1200),(750,1250),'Có',(820,1225));box(d,(20,1095,380,1210),'409; chọn lại');arrow(d,(530,1145),(380,1145),'Không',(450,1095));arrow(d,(750,1390),(750,1510))
save(im,'08-activity.png')
# State machine. Expired reservation returns application to APPROVED.
im,d=canvas(1350);txt(d,(750,30),'Trạng thái hồ sơ và giữ chỗ',True)
for rect,s in [((40,220,450,350),'PENDING'),((550,220,960,350),'APPROVED'),((1055,220,1465,350),'ROOM_HELD'),((1055,750,1465,880),'ALLOCATED'),((40,750,450,880),'CANCELLED'),((550,750,960,880),'REJECTED')]:box(d,rect,s,True)
arrow(d,(450,280),(550,280),'Duyệt',(500,205));arrow(d,(960,280),(1055,280),'Chọn',(1008,205));arrow(d,(1260,350),(1260,750),'Xác nhận',(1370,555));arrow(d,(245,350),(245,750),'Sinh viên\nhủy',(125,555))
path(d,[(450,325),(490,325),(490,815),(550,815)]);txt(d,(710,640),'Từ chối\nPENDING')
path(d,[(1260,220),(1260,125),(755,125),(755,220)]);txt(d,(1000,85),'Hết hạn: trả APPROVED')
txt(d,(750,1040),'Reservation: HELD → CONFIRMED khi xác nhận.\nHELD → RELEASED khi hết hạn hoặc xử lý bù.')
txt(d,(750,1220),'Chỉ APPROVED mới được giữ chỗ.\nDuyệt hồ sơ không thay đổi sức chứa.')
save(im,'09-state.png')
print('Generated 9 essential monochrome diagrams.')
