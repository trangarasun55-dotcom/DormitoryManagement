from docx import Document
from docx.shared import Inches, Pt, RGBColor
from docx.enum.text import WD_ALIGN_PARAGRAPH
from docx.enum.table import WD_TABLE_ALIGNMENT, WD_CELL_VERTICAL_ALIGNMENT
from docx.oxml import OxmlElement
from docx.oxml.ns import qn
from docx.enum.style import WD_STYLE_TYPE
from docx.enum.section import WD_ORIENT, WD_SECTION_START
from pathlib import Path
import json
import os

out=Path(os.environ.get("HAU_REPORT_OUTPUT", "docs/report-final.docx")); out.parent.mkdir(parents=True, exist_ok=True)
d=Document(); s=d.sections[0]
s.page_width=Inches(8.27); s.page_height=Inches(11.69)
s.different_first_page_header_footer=True
s.top_margin=Inches(.75); s.bottom_margin=Inches(.7); s.left_margin=Inches(.85); s.right_margin=Inches(.7)
for st in d.styles:
    if st.type==WD_STYLE_TYPE.PARAGRAPH:
        st.font.color.rgb=RGBColor(0,0,0); st.font.name="Times New Roman"; st._element.rPr.rFonts.set(qn("w:eastAsia"),"Times New Roman")
        if st.name=="Normal": st.font.size=Pt(13); st.paragraph_format.line_spacing=1.3; st.paragraph_format.space_after=Pt(6)
for name,size in [("Title",13),("Heading 1",13),("Heading 2",13),("Heading 3",13)]:
    st=d.styles[name]; st.font.color.rgb=RGBColor(0,0,0); st.font.name="Times New Roman"; st._element.rPr.rFonts.set(qn("w:eastAsia"),"Times New Roman"); st.font.size=Pt(size); st.font.bold=True
    st.paragraph_format.space_before=Pt(10); st.paragraph_format.space_after=Pt(5); st.paragraph_format.keep_with_next=True
for border in d.styles["Title"].element.xpath("./w:pPr/w:pBdr/w:bottom"): border.set(qn("w:val"),"nil")
h=s.header.paragraphs[0]; h.text="HỆ THỐNG ĐĂNG KÝ VÀ QUẢN LÝ CHỖ Ở KÝ TÚC XÁ"; h.alignment=WD_ALIGN_PARAGRAPH.CENTER; h.runs[0].font.size=Pt(13)
f=s.footer.paragraphs[0]; f.alignment=WD_ALIGN_PARAGRAPH.CENTER; f.add_run("Trang ").font.size=Pt(13)
fld=OxmlElement("w:fldSimple"); fld.set(qn("w:instr"),"PAGE"); f._p.append(fld)

def para(t="",style=None,b=False,i=False,a=None):
    p=d.add_paragraph(style=style)
    if t:
        r=p.add_run(t); r.bold=b or style in ["Title","Heading 1","Heading 2","Heading 3"]; r.italic=i; r.font.color.rgb=RGBColor(0,0,0); r.font.name="Times New Roman"; r._element.rPr.rFonts.set(qn("w:eastAsia"),"Times New Roman"); r.font.size=Pt(13)
    p.paragraph_format.line_spacing=1.3
    if t.startswith("Đề tài tổ chức nghiệp vụ"):p.paragraph_format.keep_together=True
    if a is not None: p.alignment=a
    return p
def shade(c,fill="FFFFFF"):
    tc=c._tc.get_or_add_tcPr(); sh=OxmlElement("w:shd"); sh.set(qn("w:fill"),fill); tc.append(sh)
def table(head,rows):
    t=d.add_table(rows=1,cols=len(head)); t.style="Table Grid"; t.alignment=WD_TABLE_ALIGNMENT.CENTER
    for j,x in enumerate(head):
        t.rows[0].cells[j].text=str(x); shade(t.rows[0].cells[j])
        for r in t.rows[0].cells[j].paragraphs[0].runs: r.font.name="Times New Roman"; r.font.size=Pt(13); r.bold=True
    for row in rows:
        cs=t.add_row().cells
        for j,x in enumerate(row):
            cs[j].text=str(x); cs[j].vertical_alignment=WD_CELL_VERTICAL_ALIGNMENT.TOP
            for pp in cs[j].paragraphs:
                pp.paragraph_format.line_spacing=1.3; pp.paragraph_format.space_after=Pt(2)
                for r in pp.runs: r.font.name="Times New Roman"; r.font.size=Pt(13)
    trPr=t.rows[0]._tr.get_or_add_trPr(); rep=OxmlElement("w:tblHeader"); rep.set(qn("w:val"),"true"); trPr.append(rep)
    for rr in t.rows:
        trPr=rr._tr.get_or_add_trPr(); trPr.append(OxmlElement("w:cantSplit"))
        for pp in rr.cells[0].paragraphs: pp.paragraph_format.keep_with_next=False
    for cc in t.rows[0].cells:
        for pp in cc.paragraphs: pp.paragraph_format.keep_with_next=True
    for cc in t.rows[1].cells:
        for pp in cc.paragraphs: pp.paragraph_format.keep_with_next=True
    # Apply widths by semantic header, keeping content within A4 margins.
    widths = {("Mã","Yêu cầu"):[.65,6.0],("Mã","Quy tắc"):[.65,6.0],("Mã","Nội dung","Kiểm chứng"):[.9,3.45,2.3],("HTTP","Endpoint","Body / quyền","Kết quả"):[.65,2.45,2.0,1.55],("Thực thể","Thuộc tính chính","Ràng buộc"):[1.3,2.8,2.55],("Thành phần","Nội dung"):[1.3,5.35],("Thành phần","Cấu hình"):[1.3,5.35],("Thông tin","Nội dung"):[1.7,4.95],("Từ","Diễn giải"):[1.3,5.35]}.get(tuple(head))
    if tuple(head)==("Nhóm kiểm thử","Kết quả thực tế","Đánh giá"):
        widths=[1.65,4.25,.75]
    if widths:
        t.autofit=False
        for rr in t.rows:
            for c,w in zip(rr.cells,widths):c.width=Inches(w)
    d.add_paragraph(""); return t
def bullets(xs):
    for n,x in enumerate(xs):
        pp=para(x,"List Bullet"); pp.paragraph_format.keep_with_next=n<len(xs)-1

def orientation(landscape=False):
    section=d.add_section(WD_SECTION_START.NEW_PAGE)
    section.orientation=WD_ORIENT.LANDSCAPE if landscape else WD_ORIENT.PORTRAIT
    section.page_width=Inches(11.69 if landscape else 8.27)
    section.page_height=Inches(8.27 if landscape else 11.69)
    section.different_first_page_header_footer=False
    section.top_margin=Inches(.65 if landscape else .75)
    section.bottom_margin=Inches(.6 if landscape else .7)
    section.left_margin=Inches(.85); section.right_margin=Inches(.7)
    return section

figure_number=0
def evidence_figure(filename,caption,description=None,width=6.45,max_height=None):
    global figure_number
    image=Path("docs/evidence")/filename
    if not image.exists():
        raise FileNotFoundError(f"Missing report evidence: {image}")
    figure_number+=1
    if description:
        pp=para(description); pp.paragraph_format.keep_with_next=True
    if max_height:
        from PIL import Image
        with Image.open(image) as im:
            width=min(width,max_height*im.width/im.height)
    pp=para(); pp.alignment=WD_ALIGN_PARAGRAPH.CENTER
    pp.paragraph_format.space_after=Pt(0); pp.paragraph_format.keep_with_next=True
    pp.add_run().add_picture(str(image),width=Inches(width))
    cp=para(f"Hình 3.{figure_number}. {caption}","Caption",i=True,a=WD_ALIGN_PARAGRAPH.CENTER)
    cp.paragraph_format.keep_with_next=False
diagram_index=0
def diagram(x,cap):
    global diagram_index
    diagram_index += 1
    files=[Path("docs/diagrams")/n for n in ["01-usecase.png","02-architecture.png","03-function-tree.png","04-erd.png","05-seq-create.png","06-seq-select.png","07-seq-confirm.png","08-activity.png","09-state.png"]]
    if diagram_index <= len(files):
        p=d.add_paragraph(); p.alignment=WD_ALIGN_PARAGRAPH.CENTER; p.paragraph_format.space_after=Pt(0)
        p.add_run().add_picture(str(files[diagram_index-1]),width=Inches(6.45))
    cp=para(cap,"Caption",i=True,a=WD_ALIGN_PARAGRAPH.CENTER)
    cp.paragraph_format.keep_with_next=False
    if diagram_index <= len(files): p.paragraph_format.keep_with_next=True
def page():
    if len(d.paragraphs)<20:d.add_page_break()


para("TRƯỜNG ĐẠI HỌC KIẾN TRÚC HÀ NỘI",b=True,a=WD_ALIGN_PARAGRAPH.CENTER)
para("BÁO CÁO BÀI TẬP LỚN",b=True,a=WD_ALIGN_PARAGRAPH.CENTER)
para("HỌC PHẦN: PHÁT TRIỂN PHẦN MỀM HƯỚNG DỊCH VỤ",b=True,a=WD_ALIGN_PARAGRAPH.CENTER)
para("")
para("HỆ THỐNG ĐĂNG KÝ VÀ QUẢN LÝ CHỖ Ở KÝ TÚC XÁ","Title",a=WD_ALIGN_PARAGRAPH.CENTER)
para("Kiến trúc hướng dịch vụ với ba dịch vụ nghiệp vụ",b=True,a=WD_ALIGN_PARAGRAPH.CENTER)
table(["Thông tin","Nội dung"],[["Giảng viên hướng dẫn","Trần Trung"],["Nhóm / lớp","Nhóm 6 – Lớp 2023CN1"],["Thành viên 1","Lương Hồng Nhung – 2355010153"],["Thành viên 2","Nguyễn Thùy Trang – 2355010197"],["Thành viên 3","Bùi Khánh Huyền – 2355010105"],["Năm thực hiện","2026"]])
para("Hà Nội, năm 2026",a=WD_ALIGN_PARAGRAPH.CENTER)
d.add_page_break()
para("LỜI MỞ ĐẦU","Title")
para("Đăng ký ở ký túc xá cần phối hợp xác minh hồ sơ, xét duyệt và phân bổ phòng. Khi những bước này diễn ra trên các biểu mẫu rời rạc, sinh viên khó theo dõi kết quả, quản trị viên khó kiểm soát sức chứa và nhiều yêu cầu đồng thời có thể gây cấp trùng. Đề tài xây dựng một Web UI và ba dịch vụ nghiệp vụ: Student Service, Dormitory Service và Registration Service.")
para("Báo cáo theo đúng ba chương: Chương 1 khảo sát, phân tích yêu cầu và lý do chọn SOA/Microservices; Chương 2 thiết kế chức năng, dữ liệu, API, dịch vụ và các sơ đồ; Chương 3 trình bày sản phẩm, triển khai, giao diện và kết quả kiểm thử thực tế.")
para("Quy trình đăng ký gồm ba bước nhập và xác nhận biểu mẫu: (1) thông tin cá nhân, liên hệ khẩn cấp; (2) học kỳ, thời gian và nhu cầu; (3) xem lại, cam đoan và gửi. Sau khi gửi, quy trình nghiệp vụ tiếp tục theo bốn mốc: nộp hồ sơ chưa chọn phòng; quản trị viên xét duyệt; sinh viên chọn phòng sau khi được duyệt; sinh viên xác nhận chỗ ở. Hồ sơ và việc giữ chỗ được quản lý bằng các trạng thái riêng.")
para("DANH MỤC TỪ VIẾT TẮT","Title")
table(["Từ","Diễn giải"],[["SOA","Service-Oriented Architecture"],["API / REST","Giao diện dịch vụ qua HTTP, dữ liệu JSON"],["JWT","JSON Web Token"],["ERD / EER","Mô hình thực thể–liên kết / mở rộng"],["TTL","Thời hạn giữ slot"],["Idempotency","Yêu cầu lặp không tạo tác động trùng"],["Correlation ID","Mã truy vết luồng liên dịch vụ"]])
d.add_page_break()
para("MỤC LỤC","Title")
for sn in ["TOC 1","TOC 2"]:
    if sn not in d.styles: d.styles.add_style(sn,WD_STYLE_TYPE.PARAGRAPH)
    d.styles[sn].font.name="Times New Roman";d.styles[sn].font.size=Pt(13)
    d.styles[sn].paragraph_format.line_spacing=1.3
    d.styles[sn].paragraph_format.space_before=Pt(0); d.styles[sn].paragraph_format.space_after=Pt(0)
tocp=para(); field=OxmlElement("w:fldSimple"); field.set(qn("w:instr"),'TOC \\o "1-2" \\h \\z \\u'); tocp._p.append(field)

d.add_page_break()
para("CHƯƠNG 1. KHẢO SÁT, PHÂN TÍCH YÊU CẦU","Heading 1")
para("1.1. Tổng quan và định nghĩa","Heading 2")
para("Hệ thống đăng ký và quản lý chỗ ở ký túc xá hỗ trợ quản lý hồ sơ sinh viên, tòa nhà/phòng, sức chứa và quá trình đăng ký. Hồ sơ là yêu cầu xét điều kiện vào ở; giữ phòng là thao tác tạm giữ một slot sau khi hồ sơ đã được duyệt; xác nhận phòng là chốt chỗ ở. Số chỗ còn khả dụng của phòng = Capacity − ReservedSlots − OccupiedSlots.")
para("SOA tổ chức ứng dụng thành các dịch vụ có trách nhiệm nghiệp vụ rõ ràng, công bố hợp đồng và giao tiếp qua giao diện thay vì truy cập cài đặt nội bộ. Microservices cụ thể hóa cách tách các miền nhỏ, chạy tiến trình riêng và quản lý dữ liệu riêng. Đề tài lựa chọn Microservices vì yêu cầu ba dịch vụ nghiệp vụ độc lập; những nguyên tắc SOA được thể hiện qua REST contract, data ownership và sự tái sử dụng dịch vụ.")
para("Ranh giới này phù hợp bài toán vì quy tắc đủ điều kiện sinh viên, sức chứa phòng và vòng đời hồ sơ thay đổi theo các nguyên nhân khác nhau. Student cung cấp điều kiện dùng lại cho nhiều quy trình; Dormitory tập trung bảo vệ bộ đếm chỗ; Registration điều phối mà không sửa trực tiếp dữ liệu hai miền còn lại. Nhóm có thể phát triển và kiểm thử từng dịch vụ riêng. Đổi lại, thiết kế phải xử lý timeout, yêu cầu lặp và lỗi giữa các bước; các cơ chế tra cứu, journal và xử lý bù là phần bắt buộc của bản cài đặt.")
para("1.2. Khảo sát hiện trạng và vấn đề","Heading 2")
para("Khảo sát dựa trên tài liệu học phần, kế hoạch nhóm và quy trình đăng ký ký túc xá được mô hình hóa trong đề tài. Các vấn đề dưới đây là cơ sở xác định yêu cầu và tình huống kiểm thử của sản phẩm.")
table(["Vấn đề","Tác động","Hướng giải quyết"],[["Hồ sơ phân tán","Khó kiểm tra điều kiện","Student làm nguồn dữ liệu chính thức"],["Chọn phòng trước xét duyệt","Giữ chỗ cho hồ sơ chưa hợp lệ","Chỉ APPROVED mới select-room"],["Tranh slot cuối","Vượt sức chứa","Dormitory kiểm tra/giữ slot nguyên tử"],["Gửi lại thao tác","Đơn hoặc slot bị trùng","Idempotency-Key và RequestId"],["Lỗi giữa các bước","Đơn/slot lệch trạng thái","Tra cứu reservation và phục hồi/bù"],["Thiếu lịch sử","Khó đối chiếu","History, Correlation ID"]])
para("1.3. Mục tiêu, đối tượng, phạm vi","Heading 2")
bullets(["Số hóa nộp hồ sơ → duyệt → chọn phòng → xác nhận.","Không giữ slot cho hồ sơ PENDING; chỉ duyệt điều kiện trước.","Không cấp vượt số chỗ khi nhiều sinh viên chọn phòng đồng thời.","Tách ba dịch vụ và lưu dữ liệu riêng; tương tác qua API.","Có UI, dữ liệu mẫu, bộ yêu cầu API và kiểm thử có minh chứng."])
table(["Vai trò","Chức năng","Quyền"],[["STUDENT","Nộp hồ sơ, theo dõi, hủy PENDING; chọn/xác nhận phòng sau duyệt; xem lưu trú và thông báo","Chỉ dữ liệu của mình"],["ADMIN","Quản lý sinh viên, tài khoản, tòa/phòng, sức chứa; xét duyệt hồ sơ; lịch sử và giám sát","Toàn bộ nghiệp vụ quản trị"]])
para("Phạm vi đăng ký ở mức phòng; phân giường cho từng sinh viên, chuyển phòng và thanh toán nằm ngoài phiên bản này. Sơ đồ giường chỉ minh họa sức chứa, không phải kết quả gán giường. Hệ thống tập trung vào hồ sơ, điều kiện đăng ký, xét duyệt và kiểm soát chỗ ở.")
para("1.4. Yêu cầu chức năng","Heading 2")
table(["Mã","Yêu cầu"],[["FR01","Đăng nhập, JWT và hai vai trò ADMIN, STUDENT."],["FR02","Sinh viên xem/cập nhật hồ sơ; dữ liệu khai báo được chụp vào đơn."],["FR03","Nộp hồ sơ ba bước, không có RoomId, trạng thái PENDING."],["FR04","Registration gọi Student kiểm tra điều kiện."],["FR05","ADMIN duyệt APPROVED hoặc từ chối REJECTED, kèm ghi chú xét duyệt."],["FR06","Chỉ APPROVED mới được chọn phòng."],["FR07","Chọn phòng tạo ROOM_HELD và reservation HELD có TTL."],["FR08","Sinh viên xác nhận phòng: đơn ALLOCATED, reservation CONFIRMED."],["FR09","Xem chi tiết/lịch sử đơn, người xử lý và ghi chú."],["FR10","Hủy PENDING; từ chối hủy khi đã phân bổ."],["FR11","Idempotency và RequestId chống lặp."],["FR12","ADMIN quản lý sinh viên, phòng, tài khoản; kiểm tra hoạt động dịch vụ."]])
para("1.5. Yêu cầu phi chức năng","Heading 2")
table(["Mã","Nội dung","Kiểm chứng"],[["NFR01","Ba tiến trình riêng","Cổng 5001,5002,5003"],["NFR02","Data ownership","Mỗi miền một data store"],["NFR03","Nhất quán sức chứa","Reserved + Occupied ≤ Capacity"],["NFR04","Bảo mật","JWT HS256, PBKDF2, role/ownership"],["NFR05","Timeout","Không chờ downstream vô hạn"],["NFR06","Phục hồi","GET reservation theo RequestId trước retry/bù"],["NFR07","Kiểm thử","API và edge cases"],["NFR08","Triển khai","Config mẫu, seed, README"]])
para("1.6. Quy tắc nghiệp vụ","Heading 2")
table(["Mã","Quy tắc"],[["BR01","Một sinh viên có tối đa một hồ sơ hiệu lực: PENDING, APPROVED, ROOM_HELD hoặc ALLOCATED."],["BR02","Nộp hồ sơ PENDING không chứa phòng và không đổi bộ đếm."],["BR03","Approve chỉ duyệt hồ sơ; không reserve, không tăng OccupiedSlots."],["BR04","Chỉ APPROVED được select-room; phòng ACTIVE, còn slot."],["BR05","ROOM_HELD giữ một slot trong thời hạn cấu hình, mặc định 24 giờ."],["BR06","confirm-room: ROOM_HELD → ALLOCATED; reservation HELD → CONFIRMED; Reserved −1, Occupied +1."],["BR07","Sinh viên hủy PENDING thì chuyển CANCELLED; chưa có reservation cần release."],["BR08","Giữ chỗ hết hạn phải release slot; hồ sơ trở về APPROVED, xóa mã phòng/giữ chỗ để chọn lại."],["BR09","Cùng RequestId không giữ thêm; cùng key khác nội dung trả 409."],["BR10","Timeout không đủ kết luận thao tác chưa thực hiện; phải tra cứu trước xử lý tiếp."]])
para("1.7. Use case tổng quát","Heading 2")
diagram("","Hình 1.1. Use case tổng quát")
para("1.8. Kết luận chương 1","Heading 2")
para("Ranh giới Student, Dormitory và Registration khớp với nguồn dữ liệu và quy tắc khác nhau. Luồng duyệt hồ sơ trước giảm giữ chỗ cho hồ sơ chưa hợp lệ, đồng thời vẫn cần chống tranh chấp ở bước chọn phòng. Đây là cơ sở thiết kế dịch vụ và kiểm thử.")

d.add_page_break()
para("CHƯƠNG 2. PHÂN TÍCH VÀ THIẾT KẾ HỆ THỐNG","Heading 1")
para("2.1. Kiến trúc, trách nhiệm và quan hệ dịch vụ","Heading 2")
diagram("","Hình 2.1. Ranh giới và quan hệ ba dịch vụ")
table(["Service","Dữ liệu","Trách nhiệm","Quan hệ"],[["Student :5001","Students, UserAccounts","Hồ sơ, eligibility, tài khoản; xác thực hỗ trợ","Registration gọi eligibility"],["Dormitory :5002","Buildings, Rooms, Reservations","Capacity, reserve/confirm/release, expiry","Registration gọi khi chọn/xác nhận"],["Registration :5003","Registrations, History, Idempotency, SagaJournal","Hồ sơ, xét duyệt, điều phối chọn/xác nhận","Gọi Student và Dormitory"],["Web UI :3000","Không store nghiệp vụ","Giao diện theo role","Gọi 3 API"]])
para("Không service nào đọc trực tiếp data store của service khác. StudentId/RoomId chỉ là tham chiếu nghiệp vụ; service sở hữu dữ liệu xác minh qua API. Luồng chọn phòng phối hợp đủ ba dịch vụ khi Registration kiểm tra lại eligibility, xác minh APPROVED và gọi Dormitory reserve. Student Service được dùng lại trong hai quy trình nộp hồ sơ (UC01) và chọn phòng sau duyệt (UC03). Dormitory tiếp tục được tái sử dụng khi chọn, xác nhận và giải phóng chỗ hết hạn.")
para("2.2. Biểu đồ phân cấp chức năng cấp 0 và cấp 1","Heading 2")
diagram("","Hình 2.2. Phân cấp chức năng")
para("2.3. Thiết kế dữ liệu và mô hình ER","Heading 2")
diagram("","Hình 2.3. Mô hình ER các miền nghiệp vụ")
para("RoomId và ReservationRequestId của hồ sơ chưa chọn phòng là rỗng; RequestId của hồ sơ vẫn có giá trị định danh riêng. Chỉ sau select-room mới gắn phòng/reservation. FloorNumber đặt trong Rooms thay vì tách thực thể Floors trong bản demo. Mô hình ER mô tả thực thể và quan hệ nghiệp vụ. Khi chạy, ứng dụng bắt buộc lưu vào MySQL: mỗi service sở hữu một database và các bảng collection có RecordKey VARCHAR(100) PRIMARY KEY cùng DataJson JSON NOT NULL. Đây là cách lưu bản ghi JSON trong MySQL, chưa phải schema quan hệ chuẩn hóa; các ID liên service chỉ là tham chiếu, được xác minh qua API.")
para("ApplicationDetails nằm trong bản ghi Registrations và thuộc miền Registration. Đây là bản chụp nội dung sinh viên khai tại thời điểm nộp; việc sửa liên hệ trong Student sau đó không tự thay nội dung đã được xét duyệt. Hồ sơ cũ hoặc API không gửi phần chi tiết vẫn đọc được; giao diện đăng ký mới luôn gửi đầy đủ phần khai báo.")
table(["Nhóm dữ liệu khai báo","Trường lưu trong ApplicationDetails","Kiểm tra"],[["Liên hệ","Email, Phone, Address","Email hợp lệ; điện thoại 10 chữ số bắt đầu bằng 0; địa chỉ bắt buộc, tối đa 500 ký tự"],["Người liên hệ khẩn cấp","EmergencyContactName, EmergencyContactPhone, EmergencyRelationship","Họ tên và quan hệ bắt buộc; điện thoại đúng định dạng"],["Nhu cầu lưu trú","Semester, Reason, SpecialNeeds","Học kỳ bắt buộc; lý do 20–500 ký tự; nhu cầu đặc biệt tối đa 300 ký tự"],["Cam đoan","DeclarationAccepted","Phải bằng true trước khi gửi; ngày kết thúc sau ngày bắt đầu"]])
table(["Thực thể","Thuộc tính chính","Ràng buộc"],[["Students","StudentId, code, name, email, status","Sinh viên ACTIVE để thực hiện nghiệp vụ"],["UserAccounts","AccountId, StudentId, username, hash, role","Username duy nhất; role chỉ ADMIN/STUDENT; password PBKDF2"],["Buildings","BuildingId, name, status","Tòa chứa nhiều phòng"],["Rooms","RoomId, BuildingId, FloorNumber, Capacity, Reserved, Occupied","Không âm, không vượt capacity"],["Reservations","RequestId, RoomId, StudentId, Status, ExpiresAt","RequestId duy nhất"],["Registrations","RegistrationId, StudentId, nullable RoomId/ReservationRequestId, dates, status","PENDING/APPROVED chưa phòng; ROOM_HELD/ALLOCATED có phòng"],["ApplicationDetails (snapshot trong Registrations)","Email, Phone, Address, EmergencyContactName/Phone/Relationship, Semester, Reason, SpecialNeeds, DeclarationAccepted","Lưu cùng đơn; không tự đổi khi hồ sơ sinh viên được cập nhật"],["History (đăng ký)","RegistrationId, Old/NewStatus, actor, time, correlation, reason","Lưu từng thay đổi và ghi chú duyệt/từ chối"],["Idempotency","Key, RequestHash, RegistrationId, ResponseJson","Cùng key khác hash 409"],["SagaJournal","OperationId, Action, State, ReservationRequestId","Lưu trước tác động từ xa; đối soát kết quả chưa rõ"]])
para("Các mã định danh, trạng thái và nội dung ghi chú dùng string; bộ đếm sức chứa dùng int; giá phòng dùng decimal; thời điểm dùng DateTime UTC. RoomId, ReservationRequestId và ReservedUntil được phép rỗng trước bước chọn phòng. ReservationId/RequestId, RegistrationId, HistoryId và khóa idempotency là các khóa nhận diện bản ghi trong miền sở hữu.")
para("Dữ liệu trình diễn gồm 200 sinh viên mô phỏng và ba tòa A, B, C. Mỗi tòa có ba tầng, mỗi tầng sáu phòng, tương đương 18 phòng/tòa và 54 phòng toàn hệ thống, tổng sức chứa 214 chỗ. Danh mục sinh viên không đồng nghĩa đã có 200 người lưu trú. Bộ seed nạp vào MySQL có 12 hồ sơ ALLOCATED và 12 reservation CONFIRMED liên kết cùng sinh viên/phòng: A206 đủ 2/2 chỗ, B204 đủ 4/4 và C202 đủ 6/6. Có 48 mốc lịch sử tương ứng bốn bước mỗi hồ sơ; đây là dữ liệu mô phỏng khởi tạo. Hai tài khoản student01 và student02 chưa có đơn để trình diễn quy trình mới.")
para("Tệp trong data/seed là nguồn nạp ban đầu, không phải kho runtime. Lần đầu, dịch vụ tạo bảng collection và chỉ thêm seed cho collection còn trống hoặc danh mục thiếu; giao dịch đã có không bị ghi đè. Ba database phải được khởi tạo trước bằng database/mysql-init.sql. Các giao dịch cũ trong thư mục services/data không được tự chuyển sang MySQL; nếu có dữ liệu cần giữ, sao lưu và chuyển đổi riêng trước khi đổi cấu hình chạy.")
para("Room bổ sung ImageUrl, Description, AreaSqm và Amenities để công bố hình ảnh và thông tin của dữ liệu mô phỏng. Building bổ sung ImageUrl, Description và FloorCount. Mỗi mã phòng có ảnh chính riêng; số bề mặt nằm nhìn thấy được đối chiếu với sức chứa 2, 4 hoặc 6, tính cả tầng trên và tầng dưới của giường tầng. Thư viện ảnh bổ sung ghi rõ ảnh tham khảo cho hành lang, góc học tập và mặt ngoài phòng. Các thông tin này không được coi là khảo sát hiện trạng HAU. Ảnh được lưu cục bộ, không phụ thuộc đường dẫn Figma tạm thời.")
para("Username duy nhất trong miền Student; một sinh viên có thể được tham chiếu bởi nhiều tài khoản khác tên đăng nhập. Tài khoản vai trò STUDENT bắt buộc có StudentId tồn tại; tài khoản ADMIN không bắt buộc liên kết hồ sơ sinh viên.")
para("2.4. Hợp đồng API","Heading 2")
para("Các API JSON công khai dùng Authorization: Bearer JWT theo quyền, X-Correlation-ID; tạo hồ sơ và chọn phòng yêu cầu Idempotency-Key. API thay đổi reservation chỉ nhận X-Service-Key từ Registration, không nhận thao tác trực tiếp từ trình duyệt. Lỗi trả code, message, correlationId. Bảng dưới trình bày hợp đồng nghiệp vụ chính; docs/api/README.md mô tả toàn bộ giao diện công bố của ba dịch vụ, gồm các API quản lý sinh viên, phòng và tài khoản. Bộ Postman bàn giao minh họa chuỗi yêu cầu quy trình đăng ký.")
table(["HTTP","Endpoint","Body / quyền","Kết quả"],[["POST","/api/auth/login","username,password","200 token + user; 401"],["GET","/api/students/{id}/eligibility","StudentId","200 eligible"],["POST","/api/registrations","Dates, note, applicationDetails; STUDENT; không roomId","201 PENDING; 400/409"],["PUT","/api/registrations/{id}/approve","ADMIN; {reason?}","APPROVED; không reserve"],["PUT","/api/registrations/{id}/reject","ADMIN; {reason} bắt buộc","REJECTED + lý do"],["PUT","/api/registrations/{id}/cancel","Chủ hồ sơ PENDING","CANCELLED"],["PUT","/api/registrations/{id}/select-room","{roomId}; chủ hồ sơ APPROVED","200 ROOM_HELD + reservedUntil"],["PUT","/api/registrations/{id}/confirm-room","Chủ hồ sơ hoặc ADMIN; ROOM_HELD","ALLOCATED + CONFIRMED"],["GET","/api/registrations/{id}/history","Chủ hồ sơ hoặc ADMIN","200 history"],["GET","/api/reservations","ADMIN","Reservation đã lưu"],["GET","/api/process-logs","ADMIN","SagaJournal đã lưu"],["POST","/api/rooms/{id}/reserve","Nội bộ: X-Service-Key; studentId,requestId,expiresAt","201 HELD; 409 ROOM_FULL"],["POST","/api/rooms/{id}/confirm","Nội bộ: X-Service-Key; requestId","200 CONFIRMED"],["POST","/api/rooms/{id}/release","Nội bộ: X-Service-Key; requestId","200 RELEASED"]])
para("POST /api/registrations nhận thêm applicationDetails theo bảng dữ liệu khai báo. Nếu có đối tượng này, máy chủ kiểm tra đầy đủ trước khi lưu; thiếu hoặc sai dữ liệu trả 400. Khóa chống lặp bao gồm nội dung khai báo: cùng key nhưng sửa nội dung trả 409. Approve nhận {reason} tùy chọn; nếu nhập thì dài 5–500 ký tự. Reject bắt buộc lý do 5–500 ký tự. Lịch sử ghi người thao tác, thời điểm, trạng thái cũ/mới và nguyên văn lý do đã chấp nhận.")
para("Hai API vận hành dành riêng ADMIN là GET /api/reservations tại Dormitory và GET /api/process-logs tại Registration. API thứ nhất đọc reservation đã lưu; API thứ hai đọc SagaJournal để theo dõi chuỗi giữ/xác nhận/xử lý bù. Chúng phục vụ màn hình quản lý và không tạo nhật ký giả từ dữ liệu hiển thị.")
para("Ví dụ select-room: request PUT /api/registrations/{id}/select-room, header Idempotency-Key: select-001, body {\"roomId\":\"ROOM-A101\"}. Thành công trả status ROOM_HELD, roomId, reservationRequestId, reservedUntil. Lỗi ROOM_UNAVAILABLE ở API chọn phòng trả HTTP 409 cùng message và correlationId. Bộ Postman kèm theo lưu token và mã hồ sơ từ response để chạy liên tiếp.")
para("2.5. Đặc tả use case","Heading 2")
table(["UC","Actor / tiền điều kiện","Luồng chính","Ngoại lệ / hậu điều kiện"],[["UC01 Nộp hồ sơ","STUDENT, hồ sơ ACTIVE, không đơn hiệu lực","Gửi không RoomId → eligibility → lưu PENDING","Key trùng trả lại; không có reservation"],["UC02 Duyệt hồ sơ","ADMIN, PENDING","Kiểm tra hồ sơ → APPROVED","Không tác động capacity"],["UC03 Chọn phòng","Chủ hồ sơ, APPROVED","Kiểm tra eligibility → reserve → lưu ROOM_HELD","Phòng đầy 409; không vượt capacity"],["UC04 Xác nhận","Chủ hồ sơ, ROOM_HELD còn hạn","Dormitory confirm → ALLOCATED","Hết hạn/khác trạng thái 409"],["UC05 Hủy hồ sơ","Chủ hồ sơ, PENDING","Chuyển CANCELLED + history","Hủy sau phân bổ bị từ chối"]])
para("Đặc tả chi tiết UC03 – Chọn phòng sau duyệt","Heading 3")
table(["Thành phần","Nội dung"],[["Kích hoạt","Sinh viên bấm chọn phòng ở màn hình phòng trống."],["Tiền điều kiện","Đã đăng nhập, là chủ hồ sơ APPROVED; hồ sơ còn hiệu lực và sinh viên đủ điều kiện."],["Luồng chính","1. UI gửi roomId và Idempotency-Key.\n2. Registration kiểm tra quyền/trạng thái, gọi Student.\n3. Lưu journal, gọi Dormitory reserve bằng RequestId.\n4. Dormitory giữ slot nguyên tử.\n5. Registration lưu ROOM_HELD, phòng, thời hạn và lịch sử; trả 200."],["Ngoại lệ","ROOM_UNAVAILABLE: trả 409, hồ sơ vẫn APPROVED. Key khác nội dung: 409. Timeout: tra cứu reservation, ghi trạng thái chưa rõ nếu chưa xác định. Lưu hồ sơ thất bại sau reserve: release bù hoặc ghi chờ bù."],["Hậu điều kiện","Thành công có đúng một reservation HELD; ReservedSlots tăng một, OccupiedSlots không đổi."]])
para("Đặc tả các use case còn lại trong quy trình chính","Heading 3")
for uc, trigger, before, flow, alternate, after in [
    ("UC01 – Nộp hồ sơ", "Sinh viên xác nhận bước gửi của biểu mẫu ba bước.", "STUDENT đã đăng nhập, hồ sơ sinh viên ACTIVE; không có đăng ký hiệu lực.", "Bước 1 nhập liên hệ và người liên hệ khẩn cấp; bước 2 nhập học kỳ, thời gian, lý do và nhu cầu; bước 3 kiểm tra, cam đoan. Gửi applicationDetails và Idempotency-Key; Registration gọi Student kiểm tra điều kiện; lưu PENDING và lịch sử Submitted; trả 201.", "Thiếu hoặc sai trường khai báo/ngày: 400. Đã có hồ sơ hiệu lực hoặc key trùng khác nội dung: 409. Cùng key và cùng nội dung: trả lại kết quả đã lưu.", "Có một hồ sơ PENDING, RoomId rỗng; snapshot khai báo đã được lưu cùng đơn; không có reservation, sức chứa phòng không đổi."),
    ("UC02 – Xét duyệt hồ sơ", "ADMIN chọn Duyệt hoặc Từ chối và nhập lý do nếu cần.", "ADMIN đã đăng nhập; hồ sơ ở trạng thái PENDING.", "Đọc hồ sơ và snapshot đã khai; gọi approve để chuyển APPROVED, hoặc reject để chuyển REJECTED; lưu người thao tác, thời điểm và lý do vào history.", "Sai quyền: 403. Không tìm thấy: 404. Hồ sơ đã qua xét duyệt: 409, giao diện tải lại trạng thái mới.", "APPROVED mở quyền chọn phòng cho sinh viên; REJECTED kết thúc hồ sơ. Cả hai không giữ phòng và không tăng số chỗ sử dụng."),
    ("UC04 – Xác nhận phòng", "Sinh viên xác nhận phòng đang giữ.", "Chủ hồ sơ đã đăng nhập; ROOM_HELD và reservation HELD còn hạn.", "Registration ghi journal, gửi confirm bằng RequestId; Dormitory đổi HELD thành CONFIRMED; Registration lưu ALLOCATED và lịch sử xác nhận; trả 200.", "Giữ chỗ hết hạn hoặc trạng thái không hợp lệ: 409. Phản hồi chậm: tra cứu reservation theo RequestId, hoàn tất theo trạng thái đã ghi; không xác nhận thêm một chỗ.", "Hồ sơ ALLOCATED, reservation CONFIRMED; ReservedSlots giảm một và OccupiedSlots tăng một, tổng chỗ đã dùng không đổi."),
    ("UC05 – Hủy hồ sơ", "Sinh viên là chủ hồ sơ chọn Hủy và xác nhận.", "STUDENT đã đăng nhập; hồ sơ PENDING.", "Registration kiểm tra chủ sở hữu và trạng thái, chuyển CANCELLED, ghi lịch sử và trả 200.", "Khác chủ hồ sơ: 403. Hồ sơ đã duyệt, giữ hoặc xác nhận phòng: 409 theo phạm vi hủy của phiên bản này.", "Hồ sơ không còn hiệu lực, sinh viên được nộp hồ sơ mới; không phát sinh giữ hoặc trả phòng vì PENDING chưa có reservation."),
]:
    para(uc,b=True).paragraph_format.keep_with_next=True
    table(["Thành phần","Nội dung"],[["Kích hoạt",trigger],["Tiền điều kiện",before],["Luồng chính",flow],["Ngoại lệ",alternate],["Hậu điều kiện",after]])
diagram("","Hình 2.4. Trình tự nộp và xét duyệt hồ sơ")
diagram("","Hình 2.5. Trình tự chọn phòng sau duyệt")
diagram("","Hình 2.6. Trình tự xác nhận phòng")
para("2.6. Hoạt động, trạng thái và tình huống đặc thù","Heading 2")
diagram("","Hình 2.7. Hoạt động nộp hồ sơ đến phân bổ")
diagram("","Hình 2.8. Máy trạng thái đăng ký")
table(["Tình huống","Thiết kế","Cách kiểm chứng"],[["Tranh slot cuối","Độc quyền cập nhật reserve","Hai hồ sơ APPROVED chọn cùng slot: 200/409"],["Gửi lặp","Idempotency-Key; RequestId","Không hồ sơ/reservation trùng"],["Hủy PENDING","Kiểm tra owner/state","CANCELLED; room counters không đổi"],["TTL giữ phòng","Expiry/reconcile","RELEASED, Reserved giảm một"],["Timeout","GET reservation trước retry/bù","Không lặp mù khi phản hồi chưa rõ"],["Lỗi lưu sau reserve","Journal bền vững; compensation release","Slot không bị giữ mồ côi"]])
para("Khi nhận timeout ở bước reserve/confirm, Registration tra cứu /api/reservations/{requestId}. Nếu đã HELD/CONFIRMED thì hoàn tất bước tương ứng; nếu chưa biết kết quả thì giữ journal để đối soát, không tạo một giữ chỗ mới. Khi giữ chỗ thành công nhưng lưu hồ sơ thất bại, thao tác release bù được thực hiện hoặc ghi COMPENSATION_REQUIRED để thử đối soát sau.")
para("Điểm hoàn tất của bước chọn phòng là lúc trạng thái ROOM_HELD và kết quả idempotency đã lưu bền. Nếu chỉ cập nhật dấu hoàn tất trong journal bị lỗi sau điểm này, hệ thống giữ nguyên kết quả thành công và để đối soát hoàn tất journal; không trả phòng bù một giao dịch đã thành công. Nếu tạo hồ sơ thất bại trước khi lưu kết quả idempotency, việc phục hồi xóa cả hồ sơ và lịch sử vừa tạo để tránh lịch sử mồ côi.")
para("2.7. Chứng minh SOA/Microservices","Heading 2")
table(["Tiêu chí","Bằng chứng"],[["Ba dịch vụ nghiệp vụ","Student, Dormitory, Registration, cổng riêng"],["Contract","REST/JSON, DTO, HTTP status, error codes"],["Đóng gói","Không truy cập dữ liệu nội bộ chéo"],["Phối hợp đủ ba","Select-room gọi Student và Dormitory từ Registration"],["Tái sử dụng","Student kiểm tra điều kiện ở UC01 và UC03; Dormitory giữ, xác nhận, trả chỗ"],["Dữ liệu riêng","Ba vùng store hoặc ba MySQL database"],["Độc lập triển khai","Có thể chạy/health từng tiến trình"]])
para("2.8. Kết luận chương 2","Heading 2")
para("Thiết kế tách hồ sơ khỏi phân bổ phòng: duyệt hồ sơ không đồng nghĩa chiếm chỗ. Điều phối ở bước chọn/xác nhận bảo vệ điều kiện và sức chứa, trong khi mỗi service chỉ sửa dữ liệu do mình sở hữu.")

d.add_page_break()
para("CHƯƠNG 3. XÂY DỰNG, TRIỂN KHAI VÀ KIỂM THỬ","Heading 1")
para("3.1. Môi trường và cấu trúc sản phẩm","Heading 2")
table(["Thành phần","Cấu hình"],[["Backend",".NET 8, ASP.NET Core Web API, C#"],["Frontend","Web UI dùng chung từ web/; cổng 3000"],["Auth","JWT HS256; mật khẩu PBKDF2"],["Dữ liệu","MySQL bắt buộc qua DORM_MYSQL_CONNECTION; kiểm thử trên MariaDB 10.4.32"],["Backend ports","Student: 5001; Dormitory: 5002; Registration: 5003"]])
para("Mã nguồn nằm tại services/StudentService, DormitoryService, RegistrationService và Common. Dữ liệu runtime nằm trong ba database MySQL tách theo service; scripts/start.ps1 yêu cầu MySQL, không chạy JSON fallback.")
para("3.2. Giao diện theo Figma và luồng sử dụng","Heading 2")
para("Giao diện kế thừa màu xanh HAU, nền kem, biểu tượng và cách chọn tòa → tầng → phòng từ mẫu Figma, sau đó được nối với API thực tế. Thanh điều hướng gọn theo đúng hai vai trò: sinh viên có Trang chủ, Đăng ký KTX, Hồ sơ của tôi, Chọn phòng và Thông tin lưu trú; ADMIN có Trang chủ, Duyệt hồ sơ, Sinh viên, Tài khoản, Quản lý phòng, Giữ chỗ, Hoạt động và Tình trạng dịch vụ. Chuông thông báo, hồ sơ cá nhân, lịch sử xét duyệt và ghi chú của người duyệt mở trực tiếp từ giao diện. Sinh viên nộp hồ sơ trước, chọn phòng sau APPROVED và xác nhận sau ROOM_HELD.")
para("Hiệu ứng xuất hiện, mở hộp thoại và phóng nhẹ ảnh hỗ trợ định hướng thao tác, có chế độ giảm chuyển động. Tìm kiếm và phân trang giúp tra cứu 200 sinh viên. Các chức năng quản lý, tài khoản và kiểm tra dịch vụ hiển thị theo quyền. Ảnh màn hình sau đây được chụp từ ứng dụng đang chạy với dữ liệu thử nghiệm cô lập và được nhúng tại từng luồng để đọc ngoại tuyến.")
para("Có 54 ảnh phòng chính duy nhất và ba ảnh tòa. Số bề mặt ngủ trong mỗi ảnh được đối chiếu với sức chứa của đúng phòng; ảnh thư viện hành lang/góc học tập/mặt ngoài được ghi riêng là tư liệu minh họa. Ảnh không xác nhận hiện trạng phòng HAU. Phông Be Vietnam Pro và Lora được lưu cục bộ để hiển thị tiếng Việt khi ngoại tuyến.")
room_audit_path=Path("docs/evidence/room-image-integrity.json")
if room_audit_path.exists():
    room_audit=json.loads(room_audit_path.read_text(encoding="utf-8-sig"))
    if room_audit.get("passed") is not True or room_audit.get("total")!=54:
        raise ValueError("The final photo audit must verify all 54 room photos before report generation.")
    para(f"Đối chiếu bộ ảnh xác nhận {room_audit['summary']['verified']}/{room_audit['total']} phòng đúng số bề mặt ngủ, không trùng tệp giữa các phòng; các ảnh tư liệu gallery được ghi riêng theo loại và không tính thay ảnh phòng.")
manifest_path=Path("docs/evidence/ui-screenshots.json")
if not manifest_path.exists():
    raise FileNotFoundError("Capture the full UI evidence manifest before building the final report.")
ui_manifest=json.loads(manifest_path.read_text(encoding="utf-8-sig"))
if any(screen.get("role", "").upper() not in {"STUDENT", "ADMIN", "PUBLIC", "TEST"} for screen in ui_manifest.get("screens", [])):
    raise ValueError("Refresh UI captures using only the current STUDENT and ADMIN roles before building the final report.")
screens=[screen for screen in ui_manifest["screens"] if screen.get("kind")!="test"]
for screen in ui_manifest.get("screens", []):
    if not (Path("docs/evidence")/screen["file"]).is_file():
        raise FileNotFoundError(f"Missing final report screenshot: {screen['file']}")
from PIL import Image
for index,screen in enumerate(screens):
    role={"STUDENT":"Sinh viên","ADMIN":"Quản trị","PUBLIC":"Truy cập công khai"}.get(screen.get("role","").upper(),screen.get("role",""))
    with Image.open(Path("docs/evidence")/screen["file"]) as capture:
        landscape_capture=capture.width/capture.height > 1.16
    orientation(landscape=landscape_capture)
    pp=para(screen.get("title",screen["caption"]),"Heading 3")
    pp.paragraph_format.page_break_before=False
    max_height=5.45 if landscape_capture else 7.75
    evidence_figure(screen["file"],screen["caption"],
                    (f"Vai trò: {role}. " + screen.get("description","")).strip(),
                    width=10 if landscape_capture else 6.45,max_height=max_height)
orientation(landscape=False)
para("Quy trình chạy thật ghi nhận phòng đã chọn không đổi số chỗ sau khi nộp và duyệt (Reserved 0, Occupied 0). Chọn phòng chuyển thành (1, 0); xác nhận chuyển thành (0, 1). Nhật ký đơn lưu đủ bốn bước. Lịch sử và thông tin khai báo hiển thị theo snapshot thực tế của hồ sơ.")
ui_checks_path=Path("docs/evidence/ui-additional-tests.json")
if ui_checks_path.exists():
    ui_checks=json.loads(ui_checks_path.read_text(encoding="utf-8-sig"))
    passed=sum(check.get("passed") is True for check in ui_checks.get("checks",[]))
    para(f"Kiểm thử trình duyệt bổ sung đạt {passed}/{ui_checks['total']} kiểm tra: lưu thông tin liên hệ, kiểm tra nhập liệu tài khoản, tạo/đổi tên tài khoản, xác nhận role ADMIN/STUDENT và health của ba dịch vụ. Không ghi nhận lỗi JavaScript.")
refresh_path=Path("docs/evidence/ui-history-refresh-tests.json")
if refresh_path.exists():
    refresh_ev=json.loads(refresh_path.read_text(encoding="utf-8-sig"))
    if refresh_ev.get("runCompleted"):
        para(f"Nút làm mới lịch sử xét duyệt được kiểm tra {refresh_ev['passed']}/{refresh_ev['total']} trường hợp trên desktop và mobile ở các mức zoom 100%, 125%, 150%. Nhãn không bị cắt, icon theo kích thước CSS 16 px và thao tác tải lại lịch sử thành công.")
gallery_path=Path("docs/evidence/ui-room-gallery-tests.json")
if gallery_path.exists():
    gallery_ev=json.loads(gallery_path.read_text(encoding="utf-8-sig"))
    if gallery_ev.get("runCompleted"):
        para(f"Gallery và ảnh phòng đạt {gallery_ev['passed']}/{gallery_ev['total']} kiểm tra trình duyệt. Tất cả ảnh được tải hoàn chỉnh trong khung 4:3, sáu thẻ phòng cùng hàng có kích thước đồng nhất; các thẻ và tab ảnh hoạt động trên desktop lẫn mobile.")
para("3.3. Kiểm thử và minh chứng","Heading 2")
para("Bộ kiểm thử API tự động chạy ba dịch vụ trên các cổng riêng và tạo ba database MySQL có tiền tố ngẫu nhiên cho từng lượt test. Kết quả đối chiếu HTTP response, trạng thái hồ sơ, reservation, lịch sử và bộ đếm sức chứa; các database tạm được xóa sau khi chạy.")
catalog_evidence=Path("docs/evidence/catalog-integrity.json")
if catalog_evidence.exists():
    catalog_ev=json.loads(catalog_evidence.read_text(encoding="utf-8-sig"))
    if catalog_ev.get("runCompleted"):
        para(f"Kiểm tra seed và cấu hình lưu trữ đạt {catalog_ev['passed']}/{catalog_ev['total']}: xác nhận 200 sinh viên, tài khoản mẫu, ba tòa, 54 phòng, sáu phòng mỗi tầng, liên kết lưu trú, sức chứa, ảnh tòa/phòng và việc không còn JSON runtime fallback. Có thể tái chạy bằng tests/backend/catalog-integrity.ps1.")
table(["Nhóm kiểm thử","Kết quả thực tế","Đánh giá"],[["Nộp và xét duyệt","201 PENDING, 200 APPROVED; chưa giữ phòng","Đạt"],["Chọn và xác nhận","200 ROOM_HELD → 200 ALLOCATED; lịch sử đủ bốn bước","Đạt"],["Quyền và trạng thái","401 truy cập trái phép; 409 chọn trước duyệt/hủy sau giữ chỗ","Đạt"],["Yêu cầu lặp","Cùng key trả cùng kết quả; key khác nội dung 409","Đạt"],["Cạnh tranh slot cuối","Hai reserve đồng thời: 201 và 409; không vượt capacity","Đạt"],["Lỗi lưu sau giữ chỗ","500; reservation được RELEASED bằng thao tác bù","Đạt"],["Phản hồi chậm","504 sau khi downstream đã ghi; reconcile khôi phục đúng giữ chỗ","Đạt"],["Hết hạn giữ chỗ","Trả hồ sơ APPROVED; chọn lại được bằng giữ chỗ mới","Đạt"],["Hủy PENDING","CANCELLED; có thể nộp và thực hiện quy trình mới","Đạt"],["Lỗi dấu hoàn tất journal","200; giữ nguyên ROOM_HELD và replay cùng kết quả, không release sai","Đạt"],["Lỗi tạo hồ sơ trước idempotency","500; rollback hồ sơ và lịch sử, không có history mồ côi","Đạt"],["Cập nhật tài khoản sai dữ liệu","Từ chối username rỗng hoặc tham chiếu sinh viên không tồn tại; đăng nhập vẫn hoạt động","Đạt"]])
db_evidence=Path("docs/evidence/mysql-profile-first-flow.json")
if db_evidence.exists():
    db_ev=json.loads(db_evidence.read_text(encoding="utf-8-sig"))
    if db_ev.get("runCompleted"):
        para(f"Toàn bộ {db_ev['passed']}/{db_ev['total']} kiểm tra API tích hợp đạt trên MariaDB 10.4.32 bằng MySqlConnector. Test dùng tiền tố database ngẫu nhiên, kiểm tra dữ liệu sau khi khởi động lại cả ba service và tự xóa đúng các database kiểm thử sau khi kết thúc.")
wizard_evidence=Path("docs/evidence/ui-wizard-tests.json")
if wizard_evidence.exists():
    wizard_ev=json.loads(wizard_evidence.read_text(encoding="utf-8-sig"))
    if wizard_ev.get("runCompleted"):
        para(f"Kiểm thử UI trên trình duyệt thật đạt {wizard_ev['passed']}/{wizard_ev['total']}: xác thực ba bước, xác nhận dữ liệu đã lưu cùng hồ sơ, duyệt/từ chối có ghi chú, mở chi tiết phòng hết chỗ, bộ đếm đúng và giao diện di động. Không có lỗi JavaScript.")
para("Hai ảnh kiểm thử tiếp theo được tạo từ đầu ra tự động: một bảng tổng hợp ca chạy và một đối chiếu mã HTTP kỳ vọng với thực tế.")
for screen in ui_manifest["screens"]:
    if screen.get("kind")=="test":
        evidence_figure(screen["file"],screen["caption"],width=6.45,max_height=7.4)
para("3.4. Hướng dẫn chạy và tái hiện tình huống","Heading 2")
for x in ["Cài .NET 8 SDK, Node.js 18 trở lên, PowerShell 7 và MySQL 8 hoặc MariaDB; trên XAMPP, bật MySQL trong Control Panel.","Mở database/mysql-init.sql, thay CHANGE_THIS_PASSWORD rồi chạy trong phpMyAdmin; script tạo ba database và user runtime. Tạo .env từ .env.example, đặt DORM_MYSQL_CONNECTION đúng mật khẩu.","Từ PowerShell ở thư mục gốc chạy ./scripts/start.ps1. Ba service tạo bảng còn thiếu và nạp seed vào MySQL; nếu chưa cấu hình hoặc kết nối thất bại, tiến trình không khởi động.","Kiểm tra GET /health tại cổng 5001, 5002, 5003 đều trả status UP; mở http://localhost:3000 và đăng nhập student01/student123.","Sinh viên nộp hồ sơ chưa chọn phòng; ADMIN admin01/admin123 duyệt; sinh viên quay lại chọn và xác nhận phòng. Đối chiếu lịch sử, reservation và bộ đếm.","Chạy database/verify.sql trong phpMyAdmin để kiểm tra database và số lượng bản ghi. Kiểm thử API trên máy chủ riêng bằng ./tests/backend/catalog-integrity.ps1 và ./tests/backend/profile-first-flow.ps1 -MySqlConnection 'Server=localhost;Port=3306;User ID=root;Password=MAT_KHAU;SslMode=Preferred'. Lệnh test tạo rồi xóa database có tiền tố dormtest_ ngẫu nhiên.","Dừng ứng dụng bằng ./scripts/stop.ps1. Không xóa các database đang dùng; các giao dịch JSON từ phiên bản cũ không được tự động chuyển sang MySQL."]: para(x,"List Number")
table(["Tài khoản mẫu","Mật khẩu","Vai trò"],[["student01, student02","student123","Sinh viên"],["admin01","admin123","Quản trị"]])
para("Bộ kiểm thử chạy trên cổng 5101–5103 và kho dữ liệu riêng, đồng thời bật DORM_ENABLE_TEST_FAULTS=true để tái hiện lỗi có kiểm soát. Các header kiểm thử không có hiệu lực khi cờ này tắt, nên không làm thay đổi luồng sử dụng mặc định.")
table(["Tình huống tái hiện","Điều khiển trong bộ test","Dữ liệu cần đối chiếu"],[["Lỗi sau khi giữ chỗ","X-Test-Registration-Save-Failure: true","Hồ sơ chưa ROOM_HELD; reservation RELEASED, ReservedSlots trở về 0"],["Chậm phản hồi sau ghi dữ liệu","X-Test-Reserve-Delay-Ms: 7000; timeout client 5 giây","Nhận 504 chưa kết luận thất bại; POST /api/registrations/reconcile tra cứu đúng RequestId và phục hồi"],["Hết hạn giữ chỗ","X-Test-Hold-Seconds: 1","Reservation RELEASED; hồ sơ APPROVED, có thể chọn lại"],["Cạnh tranh slot cuối","Hai request song song trên phòng capacity 1","Chỉ một reservation HELD; tổng giữ và sử dụng không vượt capacity"],["Lỗi dấu hoàn tất sau commit","X-Test-Saga-Completion-Save-Failure: true","Vẫn ROOM_HELD, trả 200; replay cùng key không giữ thêm và không bù sai"],["Lỗi lưu idempotency khi tạo đơn","X-Test-Create-Idempotency-Save-Failure: true","Trả 500; cả đăng ký và lịch sử vừa tạo đều được gỡ bỏ"]])
para("Giới hạn: sản phẩm được kiểm thử trên máy cá nhân với MariaDB 10.4.32, chưa đánh giá tải lớn hoặc triển khai nhiều bản sao của một dịch vụ. Mỗi database có bảng collection lưu JSON trong MySQL; thiết kế chưa tách mọi thuộc tính thành cột quan hệ chuẩn hóa. Nếu chuyển từ bản chạy JSON cũ, cần sao lưu và chuyển dữ liệu trước khi đổi cấu hình vì chương trình không tự nhập dữ liệu giao dịch từ services/data.")
para("3.5. Kết luận chương 3","Heading 2")
para("Sản phẩm thể hiện ranh giới ba dịch vụ qua các tiến trình và API riêng. Luồng nộp, duyệt, chọn và xác nhận được đối chiếu bằng dữ liệu lưu bền và kết quả kiểm thử, thay vì chỉ qua màn hình giao diện.")
para("KẾT LUẬN VÀ HƯỚNG PHÁT TRIỂN","Heading 1")
para("Đề tài tổ chức nghiệp vụ ký túc xá thành ba service có hợp đồng và dữ liệu riêng. Quy trình hồ sơ-trước tách xét điều kiện khỏi phân bổ chỗ, chỉ giữ slot khi sinh viên đã được duyệt và chủ động chọn phòng. Hướng phát triển: chuẩn hóa schema quan hệ, giám sát tập trung, chạy nhiều bản sao, phân giường và chuyển phòng theo chính sách.")
para("TÀI LIỆU THAM KHẢO","Heading 1")
for x in ["Tài liệu học phần BTL_PTPMHDV; tài liệu phân tích và kế hoạch triển khai của nhóm.","Thiết kế Figma HAU KTX và phiên bản giao diện đã hiệu chỉnh.","Mã nguồn project, hợp đồng API và kết quả kiểm thử lưu kèm sản phẩm."]: para(x,"List Bullet")
d.add_page_break()
para("PHỤ LỤC. PHÂN CÔNG VÀ BÀN GIAO","Heading 1")
table(["Thành viên","Phạm vi công việc","Minh chứng / tự đánh giá"],[["Lương Hồng Nhung\n2355010153","Registration Service, giao diện và báo cáo; cùng tích hợp, kiểm thử","services/RegistrationService, web/; báo cáo chứa ảnh giao diện và kiểm thử. Hoàn thành 100% phần việc được giao."],["Nguyễn Thùy Trang\n2355010197","Dormitory Service; cùng tích hợp và kiểm thử","services/DormitoryService; ca cạnh tranh chỗ, thời hạn giữ phòng và sức chứa. Hoàn thành 100% phần việc được giao."],["Bùi Khánh Huyền\n2355010105","Student Service; cùng tích hợp và kiểm thử","services/StudentService; hồ sơ, điều kiện và tài khoản. Hoàn thành 100% phần việc được giao."]])
para("Bảng phân công và mức hoàn thành ghi theo xác nhận của nhóm; 100% thể hiện hoàn thành phần việc được giao. Cả ba cùng tích hợp và kiểm thử, có minh chứng tại tests/backend và docs/evidence. Phân công chi tiết lưu tại docs/CONTRIBUTIONS.md.")
for st in d.styles:
    if st.type==WD_STYLE_TYPE.PARAGRAPH:
        st.font.size=Pt(13); st.paragraph_format.line_spacing=1.3
for node in d.styles.element.xpath(".//w:rFonts"):
    for attr in ["asciiTheme","hAnsiTheme","eastAsiaTheme","cstheme"]:
        node.attrib.pop(qn("w:"+attr),None)
    for attr in ["ascii","hAnsi","eastAsia","cs"]:
        node.set(qn("w:"+attr),"Times New Roman")
for node in d.part.numbering_part.element.xpath(".//w:rFonts"):
    for attr in list(node.attrib): node.attrib.pop(attr)
    for attr in ["ascii","hAnsi","eastAsia","cs"]:
        node.set(qn("w:"+attr),"Times New Roman")
for level in d.part.numbering_part.element.xpath(".//w:lvl"):
    fmt=level.find(qn("w:numFmt")); label=level.find(qn("w:lvlText"))
    if fmt is not None and label is not None and fmt.get(qn("w:val"))=="bullet":
        label.set(qn("w:val"),"•")
for pp in list(d.paragraphs) + [p for t in d.tables for row in t.rows for c in row.cells for p in c.paragraphs] + [s.header.paragraphs[0],s.footer.paragraphs[0]]:
    pp.paragraph_format.line_spacing=1.3
    for r in pp.runs:
        r.font.name="Times New Roman";r.font.size=Pt(13);r.font.color.rgb=RGBColor(0,0,0)
        rf=r._element.get_or_add_rPr().rFonts
        if rf is not None:
            for attr in ["ascii","hAnsi","eastAsia","cs"]:rf.set(qn("w:"+attr),"Times New Roman")
d.core_properties.title="Hệ thống đăng ký và quản lý chỗ ở ký túc xá"; d.core_properties.author="Nhóm 6 – 2023CN1"
d.save(out); print(out.resolve(),out.stat().st_size)

