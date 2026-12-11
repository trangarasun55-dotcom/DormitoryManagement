import json
from pathlib import Path
base=Path('docs/api');base.mkdir(parents=True,exist_ok=True)
items=[]
def req(name,method,service,path,body=None,auth=True,headers=None,test=None):
 h=[]
 if body is not None:h.append({'key':'Content-Type','value':'application/json'})
 if auth:h.append({'key':'Authorization','value':'Bearer {{'+('adminToken' if service=='admin' else 'studentToken')+'}}'})
 if headers:h += [{'key':k,'value':v} for k,v in headers.items()]
 port={'student':5001,'dormitory':5002,'registration':5003,'admin':5003}[service]
 r={'method':method,'header':h,'url':f'http://localhost:{port}{path}'}
 if body is not None:r['body']={'mode':'raw','raw':json.dumps(body,ensure_ascii=False,indent=2),'options':{'raw':{'language':'json'}}}
 o={'name':name,'request':r}
 if test:o['event']=[{'listen':'test','script':{'type':'text/javascript','exec':test.split('\n')}}]
 items.append(o)
req('01. Đăng nhập sinh viên','POST','student','/api/auth/login',{'username':'student01','password':'student123'},False,test="pm.test('HTTP 200',()=>pm.response.to.have.status(200));\nif(pm.response.code===200){const x=pm.response.json();pm.collectionVariables.set('studentToken',x.token);pm.collectionVariables.set('studentId',x.user.studentId);}")
req('02. Nộp hồ sơ (chưa chọn phòng)','POST','registration','/api/registrations',{'studentId':'{{studentId}}','startDate':'2027-01-01','endDate':'2027-06-30','note':'Đăng ký kỳ học II'},headers={'Idempotency-Key':'{{applicationKey}}','X-Correlation-ID':'{{correlationId}}'},test="pm.test('Tạo PENDING',()=>pm.expect([200,201]).to.include(pm.response.code));\nif(pm.response.code<300){const x=pm.response.json();pm.collectionVariables.set('registrationId',x.registrationId);pm.test('Chưa có phòng',()=>pm.expect(x.roomId||null).to.eql(null));}")
req('03. Đăng nhập quản trị viên','POST','student','/api/auth/login',{'username':'admin01','password':'admin123'},False,test="pm.test('HTTP 200',()=>pm.response.to.have.status(200));\nif(pm.response.code===200)pm.collectionVariables.set('adminToken',pm.response.json().token);")
req('04. Duyệt hồ sơ','PUT','admin','/api/registrations/{{registrationId}}/approve',{},test="pm.test('APPROVED',()=>pm.expect(pm.response.json().status).to.eql('APPROVED'));")
req('05. Danh sách phòng còn chỗ','GET','dormitory','/api/rooms/available',None,False,test="pm.test('HTTP 200',()=>pm.response.to.have.status(200));\nif(pm.response.code===200){const rooms=pm.response.json();if(rooms.length)pm.collectionVariables.set('roomId',rooms[0].roomId);}")
req('06. Chọn phòng sau duyệt','PUT','registration','/api/registrations/{{registrationId}}/select-room',{'roomId':'{{roomId}}'},headers={'Idempotency-Key':'{{selectionKey}}','X-Correlation-ID':'{{correlationId}}'},test="pm.test('ROOM_HELD',()=>pm.expect(pm.response.json().status).to.eql('ROOM_HELD'));")
req('07. Xác nhận phòng','PUT','registration','/api/registrations/{{registrationId}}/confirm-room',{},test="pm.test('ALLOCATED',()=>pm.expect(pm.response.json().status).to.eql('ALLOCATED'));")
req('08. Lịch sử hồ sơ','GET','registration','/api/registrations/{{registrationId}}/history')
req('09. Danh sách hồ sơ của tôi','GET','registration','/api/registrations/student/{{studentId}}')
req('10. Hủy PENDING (chạy với hồ sơ mới)','PUT','registration','/api/registrations/{{pendingRegistrationId}}/cancel',{})
req('11. Tình trạng Student','GET','student','/health',None,False)
req('12. Tình trạng Dormitory','GET','dormitory','/health',None,False)
req('13. Tình trạng Registration','GET','registration','/health',None,False)
collection={'info':{'name':'HAU KTX – Duyệt hồ sơ trước, chọn phòng sau','schema':'https://schema.getpostman.com/json/collection/v2.1.0/collection.json','description':'Luồng có dữ liệu thật. Tạo hồ sơ trước duyệt, chọn phòng và xác nhận sau APPROVED. Dùng tài khoản chưa có hồ sơ hiệu lực khi chạy lại. Không gọi reserve trực tiếp từ client.'},'variable':[{'key':k,'value':v} for k,v in {'studentToken':'','adminToken':'','studentId':'SV001','registrationId':'','pendingRegistrationId':'','roomId':'ROOM-A101','applicationKey':'{{$guid}}','selectionKey':'{{$guid}}','correlationId':'{{$guid}}'}.items()],'item':items}
for variable in collection['variable']:
 if variable['key'] in ('applicationKey','selectionKey','correlationId'): variable['value']=''
collection['event']=[{'listen':'prerequest','script':{'type':'text/javascript','exec':[
 "for (const key of ['applicationKey','selectionKey','correlationId']) { if (!pm.collectionVariables.get(key)) pm.collectionVariables.set(key, pm.variables.replaceIn('{{$guid}}')); }"
]}}]
collection['info']['description'] += ' Các khóa được tạo một lần để gửi lại cùng request không tạo dữ liệu trùng. Khi bắt đầu phiên kiểm thử mới trên dữ liệu sạch, xóa applicationKey, selectionKey và correlationId trong Collection Variables.'
(base/'HAU-KTX.postman_collection.json').write_text(json.dumps(collection,ensure_ascii=False,indent=2),encoding='utf-8')
print(len(items),'requests exported')
