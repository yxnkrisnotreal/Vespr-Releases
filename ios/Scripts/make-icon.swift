// Draws the app icon: the Windows mark (dark Y on mint). Run: swift Scripts/make-icon.swift
import CoreGraphics
import Foundation
import ImageIO
import UniformTypeIdentifiers

let size = 1024
let ctx = CGContext(data: nil, width: size, height: size, bitsPerComponent: 8, bytesPerRow: 0,
                    space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue)!
ctx.setFillColor(CGColor(srgbRed: 0xA0 / 255.0, green: 0xE8 / 255.0, blue: 0xBF / 255.0, alpha: 1))
ctx.fill(CGRect(x: 0, y: 0, width: size, height: size))  // full bleed; iOS applies its own corner mask

// Windows path "M1,2 L8,10 L15,2 M8,10 L8,18", centred on (8,10), y flipped for CoreGraphics.
let scale: CGFloat = 34
func p(_ x: CGFloat, _ y: CGFloat) -> CGPoint { CGPoint(x: 512 + (x - 8) * scale, y: 512 - (y - 10) * scale) }
ctx.move(to: p(1, 2)); ctx.addLine(to: p(8, 10)); ctx.addLine(to: p(15, 2))
ctx.move(to: p(8, 10)); ctx.addLine(to: p(8, 18))
ctx.setStrokeColor(CGColor(srgbRed: 0x13 / 255.0, green: 0x2C / 255.0, blue: 0x22 / 255.0, alpha: 1))
ctx.setLineWidth(2.6 * scale)
ctx.setLineCap(.round)
ctx.setLineJoin(.round)
ctx.strokePath()

let out = URL(fileURLWithPath: "Yxrvis/Assets.xcassets/AppIcon.appiconset/AppIcon.png")
let dest = CGImageDestinationCreateWithURL(out as CFURL, UTType.png.identifier as CFString, 1, nil)!
CGImageDestinationAddImage(dest, ctx.makeImage()!, nil)
precondition(CGImageDestinationFinalize(dest), "could not write \(out.path)")
