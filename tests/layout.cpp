#define UNICODE
#define _WIN32_WINNT 0x0A00
#include <windows.h>
#include <ras.h>
#include <stdio.h>
#define S(t) printf(#t " %zu\n",sizeof(t))
#define F(t,x) printf(#x " %zu\n",offsetof(t,x))
int main(){
S(RASENTRYW);F(RASENTRYW,dwType);F(RASENTRYW,szDeviceType);F(RASENTRYW,szDeviceName);F(RASENTRYW,dwfNetProtocols);F(RASENTRYW,dwFramingProtocol);F(RASENTRYW,dwfOptions2);F(RASENTRYW,guidId);F(RASENTRYW,dwRedialCount);F(RASENTRYW,szLocalPhoneNumber);
S(RASCONNW);F(RASCONNW,hrasconn);F(RASCONNW,szEntryName);F(RASCONNW,guidEntry);F(RASCONNW,szPhonebook);
S(RASDIALPARAMSW);F(RASDIALPARAMSW,szUserName);F(RASDIALPARAMSW,szPassword);F(RASDIALPARAMSW,szDomain);
S(RASCREDENTIALSW);F(RASCREDENTIALSW,szUserName);F(RASCREDENTIALSW,szPassword);F(RASCREDENTIALSW,szDomain);
S(RASENTRYNAMEW);F(RASENTRYNAMEW,szPhonebookPath);F(RASENTRYNAMEW,dwFlags);
S(RASCONNSTATUSW);S(RASDEVINFOW);F(RASDEVINFOW,szDeviceName);S(RASDIALEXTENSIONS);
}
