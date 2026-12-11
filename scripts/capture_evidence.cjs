/* Local evidence utility. Captures the real UI against isolated services, or renders
   stored automated-test JSON. Override PLAYWRIGHT_MODULE/CHROMIUM_PATH if needed. */
const fs=require('node:fs');
const path=require('node:path');
const {pathToFileURL}=require('node:url');
const root=path.resolve(__dirname,'..');
const out=path.join(root,'docs/evidence');
const {chromium}=require(process.env.PLAYWRIGHT_MODULE||'C:/Users/Dell/.cache/codex-runtimes/codex-primary-runtime/dependencies/node/node_modules/playwright');
const executablePath=process.env.CHROMIUM_PATH||path.join(root,'.cache/browsers/chromium-1234/chrome-win64/chrome.exe');
const viewport={width:1440,height:1000};
const evidencePort=Number(process.env.HAU_EVIDENCE_PORT||5400);
const mode=process.argv[2]||'--ui';
const manifestPath=path.join(out,'ui-screenshots.json');
const manifest=fs.existsSync(manifestPath)?JSON.parse(fs.readFileSync(manifestPath,'utf8')):{baseUrl:'http://localhost:3000',viewport,screens:[],browserErrors:[]};
manifest.mode='Actual UI against isolated services with copied synthetic seed data';
manifest.apiPorts=[evidencePort+1,evidencePort+2,evidencePort+3];
manifest.viewport=viewport;
let browser;
function persist(){manifest.capturedAt=new Date().toISOString();fs.writeFileSync(manifestPath,JSON.stringify(manifest,null,2)+'\n');}
async function snap(page,file,role,title,caption,kind='page'){
  await page.locator('.loading').waitFor({state:'hidden'}).catch(()=>{});
  await page.evaluate(()=>document.fonts.ready);
  await page.waitForFunction(()=>document.querySelectorAll('.toast').length===0,{},{timeout:6000}).catch(()=>{});
  const home=file==='ui-student-start.png'||file==='ui-student-pending.png'||file==='ui-student-approved.png'||file==='ui-student-held.png'||file==='ui-student-home.png'||file==='ui-admin-home.png';
  const originalViewport=page.viewportSize()||viewport;
  if(home)await page.setViewportSize({width:1280,height:1100});
  if(kind==='dialog')await page.setViewportSize({width:page.viewportSize().width,height:Math.max(page.viewportSize().height,1300)});
  const fullPage=kind==='page'||kind==='test';
  if(fullPage)await page.evaluate(()=>window.scrollTo(0,0));
  await page.screenshot({path:path.join(out,file),fullPage,animations:'disabled'});
  if(home||kind==='dialog')await page.setViewportSize(originalViewport);
  const item={file,role,title,caption,kind};
  const old=manifest.screens.findIndex(s=>s.file===file);
  if(old<0)manifest.screens.push(item);else manifest.screens[old]=item;
  persist();console.log('Captured '+file);
}
async function session(username,password){
  const ctx=await browser.newContext({viewport,deviceScaleFactor:1,locale:'vi-VN'});
  await ctx.addInitScript(port=>{localStorage.setItem('hau_student_api','http://localhost:'+(port+1));localStorage.setItem('hau_dorm_api','http://localhost:'+(port+2));localStorage.setItem('hau_registration_api','http://localhost:'+(port+3));},evidencePort);
  const p=await ctx.newPage();p.on('pageerror',e=>{manifest.browserErrors.push(e.message);persist();});
  await p.goto(manifest.baseUrl,{waitUntil:'networkidle'});
  if(username){await p.locator('#username').fill(username);await p.locator('#password').fill(password);await p.locator('#login-form [type=submit]').click();await p.locator('.nav-btn[data-page=home]').waitFor();await p.locator('.loading').waitFor({state:'hidden'});}
  return p;
}
async function nav(p,key){if(key==='profile')await p.locator('[data-my-profile]').first().click();else await p.locator('.nav-btn[data-page='+key+']').click();await p.locator('.loading').waitFor({state:'hidden'});}
async function closeModal(p){await p.locator('[data-close-modal]').first().click();}
async function captureUi(){
  manifest.screens=[];manifest.browserErrors=[];persist();
  const flow={timestampUtc:new Date().toISOString(),mode:manifest.mode,roomId:'ROOM-A101',stages:[]};
  async function record(stage){const room=await(await fetch('http://localhost:'+(evidencePort+2)+'/api/rooms/ROOM-A101')).json();flow.stages.push({stage,reservedSlots:room.reservedSlots,occupiedSlots:room.occupiedSlots,availableSlots:room.availableSlots});}
  const login=await session();
  await snap(login,'ui-login.png','PUBLIC','Đăng nhập','Màn hình đăng nhập sử dụng ảnh khuôn viên và nhận diện HAU; thông tin tài khoản được để trống.');
  const student=await session('student01','student123');
  await record('Before application');
  await snap(student,'ui-student-start.png','STUDENT','Trang chủ trước đăng ký','Sinh viên chưa có hồ sơ: hệ thống hướng dẫn gửi hồ sơ trước khi lựa chọn phòng.');
  await student.locator('[data-new-application]').first().click();
  await student.locator('#application-wizard').waitFor();
  await student.locator('[name=email]').fill('student01@example.edu.vn');
  await student.locator('[name=phone]').fill('0900000001');
  await student.locator('[name=address]').fill('Hà Nội');
  await student.locator('[name=emergencyContactName]').fill('Nguyễn Văn An');
  await student.locator('[name=emergencyContactPhone]').fill('0900000099');
  await student.locator('[name=emergencyRelationship]').selectOption({label:'Bố'});
  await snap(student,'ui-application-step1.png','STUDENT','Bước 1 — Thông tin cá nhân','Sinh viên kiểm tra định danh và khai thông tin liên hệ, người liên hệ khẩn cấp.');
  await student.locator('[data-wizard-next]').click();
  await student.locator('[name=semester]').selectOption({index:1});
  await student.locator('[name=startDate]').fill('2027-01-05');
  await student.locator('[name=endDate]').fill('2027-06-30');
  await student.locator('[name=reason]').fill('Gia đình ở xa trường, cần chỗ ở ổn định để thuận tiện học tập.');
  await student.locator('[name=specialNeeds]').fill('Không có nhu cầu đặc biệt.');
  await snap(student,'ui-application-step2.png','STUDENT','Bước 2 — Nhu cầu lưu trú','Thông tin học tập được đối chiếu từ hồ sơ; sinh viên nhập học kỳ, ngày ở và lý do đăng ký.');
  await student.locator('[data-wizard-next]').click();
  await student.locator('#declarationAccepted').check();
  await snap(student,'ui-application-step3.png','STUDENT','Bước 3 — Kiểm tra và xác nhận','Sinh viên xem lại toàn bộ nội dung, có thể quay lại sửa và cam đoan trước khi gửi. Bước này chưa chọn phòng.');
  await student.locator('[data-wizard-submit]').click();
  await student.locator('[data-confirm-application]').click();
  await student.locator('.status-pending').first().waitFor();
  await record('After application');
  await snap(student,'ui-student-pending.png','STUDENT','Hồ sơ chờ xét duyệt','Hồ sơ đã gửi ở trạng thái chờ duyệt; sinh viên chưa được thực hiện chọn phòng.');
  const manager=await session('admin01','admin123');
  await snap(manager,'ui-admin-home.png','ADMIN','Trang chủ quản trị','Ban quản lý theo dõi số phòng, chỗ còn trống, tỷ lệ lấp đầy và hồ sơ đang chờ xử lý.');
  await nav(manager,'rooms');
  await snap(manager,'ui-admin-rooms.png','ADMIN','Quản lý phòng','Danh sách phòng hiển thị sức chứa, số chỗ còn trống và thao tác cập nhật phòng.');
  await manager.locator('[data-room-edit]').first().click();
  await snap(manager,'ui-room-edit.png','ADMIN','Cập nhật phòng','Biểu mẫu cập nhật mã phòng, tòa nhà, loại phòng, sức chứa, giá và trạng thái hoạt động.','dialog');
  await closeModal(manager);
  await nav(manager,'registrations');
  await snap(manager,'ui-admin-registrations.png','ADMIN','Quản lý hồ sơ','Ban quản lý xét duyệt hồ sơ khi cột phòng vẫn ghi chưa chọn phòng.');
  await nav(manager,'students');
  await snap(manager,'ui-admin-students.png','ADMIN','Tra cứu sinh viên','Ban quản lý tra cứu mã sinh viên, họ tên, lớp, khoa và trạng thái để hỗ trợ xét duyệt.');
  await manager.locator('[data-student-detail]').first().click();
  await snap(manager,'ui-student-detail.png','ADMIN','Chi tiết hồ sơ sinh viên','Thông tin định danh, lớp, khoa, liên hệ và trạng thái được hiển thị trong một hộp thoại tra cứu.','dialog');
  await closeModal(manager);
  await nav(manager,'registrations');
  await manager.locator('[data-approve]').first().click();
  await manager.locator('[name=reason]').fill('Hồ sơ hợp lệ, đủ điều kiện đăng ký lưu trú.');
  await snap(manager,'ui-application-review.png','ADMIN','Xét duyệt hồ sơ','Quản trị viên ghi nhận ý kiến xét duyệt; ghi chú và người xử lý được lưu trong lịch sử.','dialog');
  await manager.locator('[data-submit-review]').click();
  await manager.locator('[data-approve]').waitFor({state:'hidden'});
  await record('After approval');
  await student.reload({waitUntil:'networkidle'});
  await student.locator('.loading').waitFor({state:'hidden'});
  await snap(student,'ui-student-approved.png','STUDENT','Hồ sơ đã được duyệt','Sau khi hồ sơ được duyệt, sinh viên mới nhận được thao tác chọn phòng.');
  await nav(student,'rooms');
  await snap(student,'ui-student-buildings.png','STUDENT','Danh sách tòa nhà','Ba tòa A, B, C có ảnh minh họa riêng; mỗi tòa có ba tầng và 18 phòng.');
  await student.locator('[data-building="Tòa A"]').first().click();
  await student.locator('[data-floor="1"]').first().click();
  await student.setViewportSize({width:1280,height:1100});
  await student.locator('.catalog-layout').evaluate(el=>window.scrollTo({top:el.getBoundingClientRect().top+window.scrollY-100,behavior:'instant'}));
  await snap(student,'ui-student-rooms.png','STUDENT','Chọn phòng sau duyệt','Sinh viên lọc và chọn trong các phòng đang hoạt động, còn chỗ; chỉ hồ sơ đã duyệt được chọn phòng.');
  await student.locator('[data-room-detail]').first().click();
  await snap(student,'ui-room-detail.png','STUDENT','Hình ảnh và tiện nghi phòng','Chi tiết phòng có ảnh riêng, diện tích, sức chứa, giá, tiện nghi và điều kiện chọn phòng.','dialog');
  for(const [view,file,title,caption] of [
    ['extra-0','ui-room-gallery-corridor.png','Hành lang theo tòa','Ảnh hành lang minh họa theo tòa của phòng đang xem.'],
    ['extra-1','ui-room-gallery-study.png','Góc học tập tham khảo','Góc học tập tham khảo cùng bộ ảnh phòng và phong cách tòa.'],
    ['extra-2','ui-room-gallery-exterior.png','Mặt ngoài phòng','Ảnh mặt ngoài phòng minh họa theo tòa, không phải ảnh hiện trạng đã xác minh.']
  ]){
    const tab=student.locator(`[data-gallery-view="${view}"]`);
    if(await tab.count()){
      await tab.click();
      await student.locator('#room-gallery-stage img').waitFor({state:'visible'});
      await student.waitForFunction(()=>{const img=document.querySelector('#room-gallery-stage img');return img&&img.complete&&img.naturalWidth>0;});
      await snap(student,file,'STUDENT',title,caption,'gallery');
    }
  }
  await closeModal(student);
  await student.setViewportSize(viewport);
  await student.locator('[data-choose-room]').first().click();
  await snap(student,'ui-room-choice.png','STUDENT','Đồng ý giữ chỗ','Hộp thoại chọn phòng công bố giá và giải thích giữ tạm chỗ trước khi xác nhận.','dialog');
  await student.locator('.modal form [type=submit]').click();
  await student.locator('.modal-backdrop').waitFor({state:'hidden'});
  await record('After selection');
  await snap(student,'ui-student-held.png','STUDENT','Phòng đang được giữ','Hệ thống giữ tạm một chỗ và chờ sinh viên xác nhận; chưa ghi tăng số chỗ đã ở.');
  await student.locator('[data-confirm-room]').first().click();
  await snap(student,'ui-room-confirmation.png','STUDENT','Xác nhận chỗ ở','Sinh viên kiểm tra thời gian lưu trú và hạn giữ chỗ trước khi hoàn tất xác nhận.','dialog');
  await student.locator('.modal form [type=submit]').click();
  await student.locator('.modal-backdrop').waitFor({state:'hidden'});
  await record('After confirmation');
  await snap(student,'ui-student-home.png','STUDENT','Trang chủ sau xác nhận','Sau xác nhận, hồ sơ có phòng ở và trạng thái đã xác nhận; chỗ giữ được chuyển sang chỗ đã sử dụng.');
  await nav(student,'registrations');
  await snap(student,'ui-student-registrations.png','STUDENT','Hồ sơ đăng ký của tôi','Sinh viên xem phòng đã đăng ký, thời gian lưu trú, ngày gửi và trạng thái xử lý.');
  await student.locator('[data-registration-detail]').first().click();
  await snap(student,'ui-registration-detail.png','STUDENT','Chi tiết đơn đăng ký','Đơn hiển thị đầy đủ mã hồ sơ, sinh viên, thời gian lưu trú, phòng, trạng thái và ghi chú.','dialog');
  await closeModal(student);
  const apiLogin=await(await fetch('http://localhost:'+(evidencePort+1)+'/api/auth/login',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({username:'student01',password:'student123'})})).json();
  const records=await(await fetch('http://localhost:'+(evidencePort+3)+'/api/registrations/student/SV001',{headers:{Authorization:'Bearer '+apiLogin.token}})).json();
  flow.registrationId=records[0].registrationId;flow.finalStatus=records[0].status;flow.applicationDetails=records[0].applicationDetails;
  flow.history=await(await fetch('http://localhost:'+(evidencePort+3)+'/api/registrations/'+encodeURIComponent(flow.registrationId)+'/history',{headers:{Authorization:'Bearer '+apiLogin.token}})).json();
  flow.browserErrors=manifest.browserErrors;
  flow.passed=JSON.stringify(flow.stages.map(x=>[x.reservedSlots,x.occupiedSlots]))===JSON.stringify([[0,0],[0,0],[0,0],[1,0],[0,1]])&&flow.finalStatus==='ALLOCATED'&&flow.history.length===4&&flow.applicationDetails?.declarationAccepted===true&&manifest.browserErrors.length===0;
  fs.writeFileSync(path.join(out,'ui-live-flow.json'),JSON.stringify(flow,null,2)+'\n');
  if(!flow.passed)throw new Error('UI workflow persistence or capacity invariant failed');
  await student.locator('[data-history]').first().click();
  await snap(student,'ui-registration-history.png','STUDENT','Lịch sử hồ sơ','Lịch sử thực tế ghi nhận lần lượt gửi hồ sơ, duyệt hồ sơ, giữ phòng và xác nhận chỗ ở.','dialog');
  await closeModal(student);
  console.log('UI workflow capture complete. Run --extra after final profile/admin UI changes.');
}
async function captureExtra(){
  const checks=[];
  const testUsername='minhchung_'+Date.now().toString().slice(-6);
  function check(name,condition){checks.push({name,passed:!!condition});if(!condition)throw new Error('Browser check failed: '+name);}
  const student=await session('student01','student123');
  await nav(student,'profile');
  await snap(student,'ui-student-profile.png','STUDENT','Hồ sơ cá nhân','Sinh viên kiểm tra thông tin định danh, lớp, khoa và thông tin liên hệ của mình.');
  const edit=student.locator('[data-edit-profile]');
  if(await edit.count()){
    await edit.click();await snap(student,'ui-student-profile-edit.png','STUDENT','Cập nhật liên hệ','Sinh viên cập nhật các thông tin liên hệ được cho phép; thông tin định danh được bảo toàn.','dialog');
    await student.locator('.modal [name=phone]').fill('0900000088');
    await student.locator('.modal form [type=submit]').click();
    await student.locator('.modal-backdrop').waitFor({state:'hidden'});
    await student.reload({waitUntil:'networkidle'});await student.locator('.loading').waitFor({state:'hidden'});await nav(student,'profile');
    check('Student contact update survives page reload',await student.locator('.profile-info-item').filter({hasText:'0900000088'}).count()===1);
    await student.locator('[data-edit-profile]').click();await student.locator('.modal [name=phone]').fill('0900000001');await student.locator('.modal form [type=submit]').click();await student.locator('.modal-backdrop').waitFor({state:'hidden'});
  }
  await nav(student,'residence');
  await snap(student,'ui-student-residence.png','STUDENT','Thông tin lưu trú','Chỗ ở đã xác nhận hiển thị phòng, tòa, thời gian lưu trú, sức chứa và thông tin liên quan.');
  await student.locator('#notice-btn').click();
  await snap(student,'ui-student-notifications.png','STUDENT','Thông báo hồ sơ','Thông báo lấy từ lịch sử hồ sơ thực tế; có trạng thái đọc và liên kết xem đơn.');
  await student.keyboard.press('Escape');
  await nav(student,'rooms');
  await student.locator('[data-building="Tòa A"]').first().click();
  await student.locator('[data-floor="2"]').first().click();
  const imageMetrics=await student.locator('.room-photo').evaluateAll(els=>els.map(el=>{const r=el.getBoundingClientRect();return {width:r.width,height:r.height,naturalWidth:el.naturalWidth,naturalHeight:el.naturalHeight,complete:el.complete};}));
  check('Room cards use equal full-frame 4:3 images',imageMetrics.length===6&&imageMetrics.every(x=>x.complete&&Math.abs(x.width/x.height-4/3)<.01&&x.naturalWidth===1200&&x.naturalHeight===900)&&Math.max(...imageMetrics.map(x=>x.width))-Math.min(...imageMetrics.map(x=>x.width))<1&&Math.max(...imageMetrics.map(x=>x.height))-Math.min(...imageMetrics.map(x=>x.height))<1);
  const firstRoom=student.locator('[data-room-detail]').first();
  await firstRoom.click();
  const galleryMetrics=[];
  for(const view of ['extra-0','extra-1','extra-2']){
    const tab=student.locator(`[data-gallery-view="${view}"]`);if(!await tab.count())continue;
    await tab.click();
    galleryMetrics.push(await student.locator('#room-gallery-stage img').evaluate(el=>{const r=el.getBoundingClientRect();return {width:r.width,height:r.height,naturalWidth:el.naturalWidth,naturalHeight:el.naturalHeight,complete:el.complete};}));
  }
  check('All room gallery photos share the complete 4:3 frame',galleryMetrics.length===3&&galleryMetrics.every(x=>x.complete&&Math.abs(x.width/x.height-4/3)<.01&&x.naturalWidth===1200&&x.naturalHeight===900));
  await closeModal(student);
  await snap(student,'ui-room-full-catalog.png','STUDENT','Phòng hết chỗ','Phòng A206 đã đủ hai sinh viên: ảnh giảm màu, có nhãn hết chỗ và không cho chọn. Chi tiết vẫn được xem.');
  await student.locator('[data-room-detail="ROOM-A206"]').first().click();
  await snap(student,'ui-room-full-detail.png','STUDENT','Chi tiết phòng hết chỗ','Chi tiết đối chiếu sức chứa, số đã ở, số đang giữ, số còn trống và gợi ý phòng khác.','dialog');
  await closeModal(student);
  const admin=await session('admin01','admin123');
  await nav(admin,'profile');
  await snap(admin,'ui-admin-profile.png','ADMIN','Hồ sơ quản trị viên','Ảnh nền và biểu tượng mở hồ sơ tài khoản; quản trị viên có thể chỉnh thông tin tài khoản của mình.');
  await nav(admin,'reservations');
  await snap(admin,'ui-admin-capacity.png','ADMIN','Sức chứa các tòa nhà','Tổng sức chứa, số chỗ đã ở, đang giữ và còn trống được suy ra từ dữ liệu phòng và reservation.');
  await admin.locator('[data-reservation-tab="reservations"]').click();
  await snap(admin,'ui-admin-reservations.png','ADMIN','Danh sách giữ chỗ','Dữ liệu giữ chỗ lấy qua API Dormitory, có trạng thái và thời hạn.');
  await admin.locator('[data-reservation-tab="allocated"]').click();
  await snap(admin,'ui-admin-allocated.png','ADMIN','Danh sách sinh viên lưu trú','Quản trị viên tra cứu các hồ sơ đã xác nhận chỗ ở và phòng tương ứng.');
  await nav(admin,'activity');
  await snap(admin,'ui-admin-activity.png','ADMIN','Hoạt động và lịch sử xử lý','Lịch sử xét duyệt thực tế đi cùng nhật ký điều phối, có thể truy vết theo mã hồ sơ.');
  const process=admin.locator('[data-process-detail]');
  if(await process.count()){
    await process.first().click();
    await snap(admin,'ui-admin-process-detail.png','ADMIN','Truy vết thao tác điều phối','Nhật ký saga lưu mã liên kết, trạng thái và thông tin đối soát của thao tác; không tạo log giả của dịch vụ khác.','dialog');
    await closeModal(admin);
  }
  await admin.locator('#notice-btn').click();
  await snap(admin,'ui-admin-notifications.png','ADMIN','Thông báo hoạt động','Quản trị viên xem thông báo mới từ lịch sử hồ sơ và mở chi tiết để xử lý.');
  await admin.keyboard.press('Escape');
  await nav(admin,'students');
  await snap(admin,'ui-admin-students.png','ADMIN','Quản lý sinh viên','Quản trị viên quản lý danh sách sinh viên và được cấp thao tác thêm hồ sơ sinh viên.');
  await admin.locator('[data-add-student]').click();
  await snap(admin,'ui-student-create.png','ADMIN','Thêm sinh viên','Biểu mẫu thêm sinh viên gồm mã, họ tên, email, số điện thoại, lớp và khoa.','dialog');
  await closeModal(admin);
  for(const key of ['accounts','health']){
    const btn=admin.locator('.nav-btn[data-page='+key+']');
    if(!await btn.count())continue;
    await nav(admin,key);
    if(key==='accounts'){
      await snap(admin,'ui-admin-accounts.png','ADMIN','Quản lý tài khoản','Quản trị viên tra cứu tài khoản, phân quyền và trạng thái truy cập hệ thống.');
      const add=admin.locator('[data-add-account]');
      if(await add.count()){
        await add.click();await snap(admin,'ui-account-create.png','ADMIN','Cấp tài khoản','Quản trị viên cấp tài khoản theo vai trò và liên kết sinh viên tương ứng.','dialog');
        check('Blank account username is blocked by browser validation',await admin.locator('.modal [name=username]').evaluate(el=>!el.checkValidity()));
        await admin.locator('.modal [name=username]').fill(testUsername);await admin.locator('.modal [name=password]').fill('Evidence123!');await admin.locator('.modal [name=role]').selectOption('ADMIN');
        await admin.locator('.modal form [type=submit]').click();await admin.locator('.modal-backdrop').waitFor({state:'hidden'});
        const row=admin.locator('tbody tr').filter({hasText:testUsername});await row.waitFor();
        check('Admin account creation appears in refreshed table',await row.count()===1);
        await row.locator('[data-edit-account]').click();
        await snap(admin,'ui-account-edit.png','ADMIN','Chỉnh sửa tài khoản','Quản trị viên cập nhật tên đăng nhập, vai trò và trạng thái; để trống mật khẩu để giữ mật khẩu hiện tại.','dialog');
        await admin.locator('.modal [name=username]').fill(testUsername+'_moi');await admin.locator('.modal form [type=submit]').click();await admin.locator('.modal-backdrop').waitFor({state:'hidden'});
        const renamed=admin.locator('tbody tr').filter({hasText:testUsername+'_moi'});await renamed.waitFor();
        check('Admin account rename persists in refreshed table',await renamed.count()===1);
        const newManager=await session(testUsername+'_moi','Evidence123!');
        check('Renamed account signs in with unchanged password',await newManager.locator('.nav-btn[data-page=home]').count()===1);
        check('Renamed administrator retains administration navigation',await newManager.locator('.nav-btn[data-page=accounts]').count()===1);
      }
    }else{
      await admin.locator('[data-check-services]:not([disabled])').waitFor();
      check('All three business-service health checks return UP',await admin.locator('tbody .status-active').count()===3);
      await snap(admin,'ui-admin-services.png','ADMIN','Tình trạng dịch vụ','Màn hình kiểm tra trạng thái kết nối của ba dịch vụ nghiệp vụ đang chạy độc lập.');
    }
  }
  fs.writeFileSync(path.join(out,'ui-additional-tests.json'),JSON.stringify({timestampUtc:new Date().toISOString(),mode:manifest.mode,passed:checks.every(x=>x.passed),total:checks.length,checks,browserErrors:manifest.browserErrors},null,2)+'\n');
  console.log('Additional screens complete');
}
const esc=s=>String(s??'').replace(/[&<>"']/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
function loadJson(name){const p=path.join(out,name);return fs.existsSync(p)?JSON.parse(fs.readFileSync(p,'utf8').replace(/^\uFEFF/,'')):null;}
async function captureTests(){
  const suites=['mysql-profile-first-flow.json'].map(name=>({name,data:loadJson(name)})).filter(s=>s.data&&s.data.runCompleted);
  const formatDate=value=>new Intl.DateTimeFormat('vi-VN',{timeZone:'Asia/Bangkok',dateStyle:'short',timeStyle:'medium'}).format(new Date(value));
  const storage=()=> 'MySQL · CSDL kiểm thử độc lập';
  const invariantLabels=['Gửi hoặc duyệt hồ sơ chưa giữ chỗ, chưa ghi tăng số chỗ đã ở.','Sinh viên chỉ chọn phòng sau duyệt; yêu cầu xác nhận từ sinh viên khác bị từ chối.','Gửi lại cùng khóa không tạo hồ sơ hoặc lần giữ chỗ trùng.','Xác nhận chỉ chuyển chỗ giữ sang chỗ đã ở một lần.','Lỗi lưu hồ sơ sau giữ chỗ được xử lý bù bằng cách trả lại chỗ đã giữ.','Phản hồi chậm sau khi giữ chỗ phải được tra cứu và đối chiếu kết quả.','Chỗ giữ được trả hoặc hết hạn cho phép chọn lại, không tăng số chỗ đã ở.','Hai yêu cầu đồng thời tranh một chỗ: một HTTP 201, một HTTP 409.','Lỗi ghi dấu hoàn tất nhật ký vẫn bảo toàn chỗ giữ và kết quả gửi lại.','Lỗi tạo hồ sơ hoàn tác cả hồ sơ lẫn lịch sử; cùng khóa được thử lại.','Mã sinh viên không trùng; cập nhật tài khoản sai không làm hỏng đăng nhập.','Chỉ ADMIN và STUDENT được chấp nhận; token vai trò cũ không truy cập API được bảo vệ.','Biểu mẫu ba bước được kiểm tra, lưu thành snapshot và dùng để phát hiện khóa chống lặp sai nội dung.','API danh sách vận hành yêu cầu ADMIN và trả đúng reservation cùng nhật ký saga đã lưu.','Hồ sơ và nhật ký còn nguyên sau khi khởi động lại với MySQL.','Ghi chú duyệt và lý do từ chối được lưu trong lịch sử xử lý.'];
  const caseLabels={'direct room hold bypass':'Chặn gọi giữ chỗ trực tiếp từ trình duyệt','create':'Gửi hồ sơ chưa chọn phòng','same create key replay':'Gửi lại hồ sơ với cùng khóa','same create key conflicting body':'Cùng khóa nhưng nội dung hồ sơ khác','selection before approval':'Chặn chọn phòng trước khi được duyệt','select room despite final journal marker failure':'Lỗi dấu hoàn tất nhật ký sau khi giữ chỗ','same select key replay':'Gửi lại thao tác chọn phòng','confirm room':'Xác nhận chỗ ở','foreign student confirmation':'Chặn xác nhận hồ sơ của sinh viên khác','injected registration persistence failure':'Lỗi lưu hồ sơ sau khi dịch vụ phòng đã giữ chỗ','slow committed reserve response':'Chậm phản hồi sau khi đã giữ chỗ','timeout reconciliation':'Tra cứu, đối chiếu sau phản hồi chưa rõ','expired hold reconciliation':'Đối chiếu chỗ giữ đã hết hạn'};
  const card=s=>`<article><span class="tag">${storage(s)}</span><h2>${s.data.passed}/${s.data.total} yêu cầu API đạt</h2><p>Hoàn tất: ${esc(formatDate(s.data.timestampUtc))} (UTC+7)</p><p>Nguồn: ${esc(s.name)}</p></article>`;
  const tables=suites.map(s=>`<section><h2>${esc(s.data.storage)} · Kết quả yêu cầu HTTP</h2><table><thead><tr><th>STT</th><th>Trường hợp kiểm thử</th><th>HTTP mong đợi</th><th>HTTP thực tế</th><th>Kết quả</th></tr></thead><tbody>${s.data.tests.map((t,i)=>`<tr><td>${i+1}</td><td>${esc(t.name)}</td><td>${esc(t.expectedStatus)}</td><td>${esc(t.actualStatus)}</td><td>${t.passed?'ĐẠT':'KHÔNG ĐẠT'}</td></tr>`).join('')}</tbody></table><h2>Các bất biến đã xác minh</h2><ol>${(s.data.verifiedInvariants||[]).map(x=>`<li>${esc(x)}</li>`).join('')}</ol></section>`).join('');
  const features=(suites[0]?.data.verifiedInvariants||[]).map((x,i)=>`<tr><td>${i+1}</td><td>${esc(invariantLabels[i]||x)}</td><td>ĐẠT</td></tr>`).join('');
  const selected=(suites[0]?.data.tests||[]).filter(t=>Object.hasOwn(caseLabels,t.name));
  const preview=`<section id="http-preview"><h2>Trích ${selected.length} yêu cầu HTTP · MySQL</h2><p>Kết quả đọc trực tiếp từ mysql-profile-first-flow.json; bộ kiểm thử đầy đủ gồm ${suites[0]?.data.total||0} yêu cầu.</p><table><thead><tr><th>STT</th><th>Tình huống</th><th>HTTP mong đợi</th><th>HTTP thực tế</th><th>Kết quả</th></tr></thead><tbody>${selected.map((t,i)=>`<tr><td>${i+1}</td><td>${caseLabels[t.name]}</td><td>${t.expectedStatus}</td><td>${t.actualStatus}</td><td>${t.passed?'ĐẠT':'KHÔNG ĐẠT'}</td></tr>`).join('')}</tbody></table><p class="source">Các phản hồi lỗi 4xx/5xx ở ca thử lỗi được so sánh với giá trị mong đợi. Xem toàn bộ kết quả trong mysql-profile-first-flow.json.</p></section>`;
  const html=`<!doctype html><html lang="vi"><meta charset="utf-8"><title>Kết quả kiểm thử HAU KTX</title><style>*{box-sizing:border-box}body{margin:0;background:white;color:black;font:18px/1.3 'Times New Roman',serif}main{max-width:1280px;margin:auto;padding:32px 42px}h1{font-size:30px;margin:6px 0 8px}h2{font-size:24px;margin:12px 0}p{margin:6px 0}.eyebrow{font-size:16px;letter-spacing:2px}header{border-bottom:2px solid black;padding-bottom:18px}.cards{display:grid;grid-template-columns:1fr 1fr;gap:20px;margin:22px 0}article{border:1px solid black;padding:18px}.tag{font-size:17px}.note{font-size:17px}table{width:100%;border-collapse:collapse}th,td{border:1px solid black;padding:9px 11px;text-align:left}th{font-weight:bold}td:last-child{font-weight:bold;white-space:nowrap}.invariants{margin-top:20px}.invariants h2{margin:0 0 12px}.invariants td{padding:9px 11px}section{margin-top:42px}li{margin:6px 0}.source{font-size:16px;margin-top:16px}</style><main><header><div class="eyebrow">HAU KTX · NHÓM 6 · 2023CN1</div><h1>Kết quả kiểm thử API tự động</h1><p>Ba dịch vụ nghiệp vụ độc lập · luồng duyệt hồ sơ trước khi chọn phòng</p><p class="note">Trang minh chứng được sinh trực tiếp từ các tệp JSON do mã kiểm thử thực thi tạo ra.</p></header><div class="cards">${suites.map(card).join('')}</div><div class="invariants"><h2>Quy tắc nghiệp vụ và xử lý sự cố đã kiểm tra</h2><table><thead><tr><th>STT</th><th>Bất biến được kiểm tra bởi mã kiểm thử</th><th>Kết quả</th></tr></thead><tbody>${features}</tbody></table></div><p class="source">Mã chạy: tests/backend/profile-first-flow.ps1. HTTP 4xx/5xx ở ca kiểm thử lỗi là kết quả mong đợi, không phải lỗi của bộ kiểm thử.</p>${tables}</main></html>`;
  const finalHtml=html.replace('<header>','<div id="test-overview"><header>').replace(`${tables}</main>`,`</div>${preview}${tables}</main>`).replace('</style>','#test-overview,#http-preview{background:white;padding:20px}#http-preview{margin-top:24px}</style>');
  const htmlPath=path.join(out,'test-results.html');fs.writeFileSync(htmlPath,finalHtml);
  const p=await browser.newPage({viewport:{width:1280,height:1020}});await p.goto(pathToFileURL(htmlPath).href);
  await snap(p,'test-results-summary.png','TEST','Tổng hợp kiểm thử API','Màn hình tổng hợp được sinh từ kết quả kiểm thử API tự động thực tế, gồm số ca đạt và các bất biến nghiệp vụ đã kiểm tra.','test');
  await p.locator('#test-overview').screenshot({path:path.join(out,'test-results-summary.png')});
  await p.setViewportSize(viewport);
  await p.locator('#http-preview').screenshot({path:path.join(out,'test-results-http.png')});
  manifest.screens=manifest.screens.filter(s=>s.file!=='test-results-http.png');manifest.screens.push({file:'test-results-http.png',role:'TEST',title:'Chi tiết kiểm thử HTTP',caption:'Bảng kết quả kiểm thử tự động hiển thị mã HTTP mong đợi và mã thực tế của từng tình huống.',kind:'test'});persist();
  console.log('Test views regenerated from '+suites.map(s=>s.name+':'+s.data.passed+'/'+s.data.total).join(', '));
}
(async()=>{
  fs.mkdirSync(out,{recursive:true});browser=await chromium.launch({headless:true,executablePath});
  try{if(mode==='--tests')await captureTests();else if(mode==='--extra')await captureExtra();else await captureUi();}
  finally{await browser.close();}
})().catch(e=>{console.error(e);process.exitCode=1});
