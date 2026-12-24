// The marker program for a Linux inside WSL or a virtual machine. Only the standard library, so nothing is downloaded.
//
//	marker <seconds> <documentation address> <dns server or -> [address in the home network]
package main

import (
	"fmt"
	"net"
	"os"
	"strconv"
	"strings"
	"syscall"
	"time"
)

func question(name string) []byte {
	packet := []byte{1, 2, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0}
	for _, label := range strings.Split(name, ".") {
		packet = append(packet, byte(len(label)))
		packet = append(packet, label...)
	}
	return append(packet, 0, 0, 1, 0, 1)
}

func udp(address string, data []byte) bool {
	connection, err := net.Dial("udp", address)
	if err != nil {
		return false
	}
	defer connection.Close()
	_, err = connection.Write(data)
	return err == nil
}

func main() {
	if len(os.Args) < 4 {
		fmt.Println("marker <seconds> <address> <dns server or ->")
		return
	}
	seconds, _ := strconv.Atoi(os.Args[1])
	target, server := os.Args[2], os.Args[3]
	if server == "-" {
		text, _ := os.ReadFile("/etc/resolv.conf")
		for _, line := range strings.Split(string(text), "\n") {
			if fields := strings.Fields(line); len(fields) > 1 && fields[0] == "nameserver" {
				server = fields[1]
			}
		}
	}
	interfaces, _ := net.Interfaces()
	for _, i := range interfaces {
		addresses, _ := i.Addrs()
		fmt.Println("interface", i.Name, addresses)
	}
	fmt.Println("dns server", server)
	home := ""
	if len(os.Args) > 4 {
		home = os.Args[4]
	}
	var tcp, udpSent, names, pings, web int
	end := time.Now().Add(time.Duration(seconds) * time.Second)
	raw, rawError := syscall.Socket(syscall.AF_INET, syscall.SOCK_RAW, syscall.IPPROTO_ICMP)
	for n := 0; time.Now().Before(end); n++ {
		go func() {
			if c, err := net.DialTimeout("tcp", net.JoinHostPort(target, "20021"), 400*time.Millisecond); err == nil {
				c.Close()
			}
		}()
		tcp++
		if home != "" {
			udp(net.JoinHostPort(home, "20012"), []byte("ONIONHOP-MARKER-PACKET"))
		}
		if udp(net.JoinHostPort(target, "20022"), []byte("ONIONHOP-MARKER-PACKET")) {
			udpSent++
		}
		if server != "" && server != "-" && udp(net.JoinHostPort(server, "53"), question(fmt.Sprintf("q%d.wsl.onionhop-marker.example", n))) {
			names++
		}
		if rawError == nil {
			echo := []byte{8, 0, 0xf7, 0xff - byte(n), 0, 0, 0, byte(n)}
			ip := net.ParseIP(target).To4()
			if syscall.Sendto(raw, echo, 0, &syscall.SockaddrInet4{Addr: [4]byte{ip[0], ip[1], ip[2], ip[3]}}) == nil {
				pings++
			}
		}
		time.Sleep(100 * time.Millisecond)
	}
	// Does this Linux get out at all? A real answer from a public DNS server over TCP.
	if c, err := net.DialTimeout("tcp", "1.1.1.1:53", 5*time.Second); err == nil {
		web = 1
		c.Close()
	} else {
		fmt.Println("tcp 1.1.1.1:53", err)
	}
	fmt.Printf("sent tcp=%d udp=%d names=%d pings=%d reached-the-internet=%d\n", tcp, udpSent, names, pings, web)
}
