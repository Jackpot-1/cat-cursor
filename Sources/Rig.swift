import Foundation
import simd

/// Canvas: 240 x 220 units, ground point of the cat at (120, 58), y up.
let canvasW: Float = 240, canvasH: Float = 220
let originU = V2(120, 58)
private let camS: Float = 0.42, camC: Float = 0.9075     // camera looks down about 25 degrees

struct Prim {               // one rounded bone, already projected to the screen
    var a: SIMD4<Float>     // x, y, depth, radius
    var b: SIMD4<Float>
    var sh: SIMD4<Float>    // shadow end points on the ground
    var up: SIMD4<Float>    // "back of the cat" direction in view space, w = blend softness
    var info: SIMD4<Float>  // part, t0, t1, which ear (1 or -1)
}
struct Uniforms {
    var view = SIMD4<Float>()       // px per unit, height px, prim count, time
    var headC = SIMD4<Float>(), headF = SIMD4<Float>(), headL = SIMD4<Float>(), headU = SIMD4<Float>()
    var fur = SIMD4<Float>(), fur2 = SIMD4<Float>(), eye = SIMD4<Float>(), pupil = SIMD4<Float>(), outline = SIMD4<Float>()
    var line = SIMD4<Float>(), inner = SIMD4<Float>(), acc = SIMD4<Float>()
    var p1 = SIMD4<Float>()         // pattern, outline width, eye mode, eye open
    var p2 = SIMD4<Float>()         // mouth, spinner (-1 = none), nose, eye size
    var p3 = SIMD4<Float>()         // shadow alpha, pupil size, animal, unused
}
enum Part: Float { case body = 0, neck, head, foreleg, forelow, hindleg, hindlow, paw, ear, tail, acc, white, muzzle, quill, quillCoat, figure, panel, trim, energy, weapon, mouthInterior, helmet, chargedFin, mask, shell, pearl }

struct RigFrame {
    var prims: [Prim] = []
    var u = Uniforms()
    var head = V2(), earTop = V2(), paw = V2(), attackBase = V2(), attackDir = V2()
    var bones: [[V2]] = []
}

func projectGround(_ x: Float, _ y: Float) -> V2 { V2(x, y * camS) }

func buildRig(_ pose: Pose, style s: Style, heading: Float, eyes: EyeMode, spinner: Float, time: Float, shadow: Float = 1, wind: Float = 0, attackAge: Float = -1, attackDirection: Float = 1) -> RigFrame {
    var pose = pose
    if s.animal == .hedgehog {
        pose.hip.z *= 0.82; pose.chest.z *= 0.82; pose.head.z *= 0.79
    }
    var out = RigFrame()
    let ch = cos(heading), sh = sin(heading)
    let cx = cos(pose.rollX), sx = sin(pose.rollX), cy = cos(pose.rollY), sy = sin(pose.rollY)
    let pivot: Float = s.animal == .clam ? 17 : (s.animal == .vader || s.animal == .godzilla) ? 44 : 23
    let rolling = abs(pose.rollX) > 0.01 || abs(pose.rollY) > 0.01

    func rot(_ v: V3) -> V3 {
        guard rolling else { return v }
        let a = V3(v.x * cy + v.z * sy, v.y, -v.x * sy + v.z * cy)
        return V3(a.x, a.y * cx - a.z * sx, a.y * sx + a.z * cx)
    }
    func world(_ p: V3) -> V3 {
        var q = p; q.z -= pivot; q = rot(q); q.z += pivot
        q.x *= 1 - pose.squash * 0.5; q.y *= 1 - pose.squash * 0.5; q.z = q.z * (1 + pose.squash) + pose.lift
        return V3(q.x * ch - q.y * sh, q.x * sh + q.y * ch, q.z)
    }
    func viewDir(_ d: V3) -> V3 {
        let q = rot(d), w = V3(q.x * ch - q.y * sh, q.x * sh + q.y * ch, q.z)
        return V3(w.x, w.y * camS + w.z * camC, -w.y * camC + w.z * camS)
    }
    func proj(_ w: V3) -> V3 { V3(w.x + originU.x, w.y * camS + w.z * camC + originU.y, -w.y * camC + w.z * camS) }
    func ground(_ w: V3) -> V2 { V2(w.x + w.z * 0.24 + originU.x, (w.y - w.z * 0.02) * camS + originU.y - 1) }
    func flat(_ p: V3) -> V2 { let q = proj(world(p)); return V2(q.x, q.y) }

    func add(_ a: V3, _ ra: Float, _ b: V3, _ rb: Float, _ part: Part, k: Float, up: V3 = V3(0, 0, 1), t0: Float = 0, t1: Float = 1, side: Float = 0) {
        let wa = world(a), wb = world(b), pa = proj(wa), pb = proj(wb), ga = ground(wa), gb = ground(wb), u = viewDir(up)
        out.prims.append(Prim(a: SIMD4(pa, ra), b: SIMD4(pb, rb), sh: SIMD4(ga.x, ga.y, gb.x, gb.y), up: SIMD4(u, k), info: SIMD4(part.rawValue, t0, t1, side)))
    }

    // A scalloped bivalve: two fans of rounded ribs rotate around the same hinge.
    if s.animal == .clam {
        let age = attackAge
        let snap: Float = age >= 0 ? smooth(age / 0.075) * (1 - smooth((age - 0.22) / 0.19)) : 0
        let sleeping: Float = eyes == .closed ? 1 : 0
        let shut = max(snap, max(pose.tuck, sleeping))
        let hop: Float = max(0, max(pose.fl.z, pose.fr.z, pose.hl.z, pose.hr.z) - 5) * 0.36 * (1 - pose.tuck)
        let opening: Float = (0.97 + 0.045 * sin(time * 2.5)) * (1 - shut) + 0.08
        let hinge = V3(-13, 0, 10 + hop)
        let breadth = max(0.65, min(1.5, s.chub))
        let radial = max(0.7, min(1.4, s.head))
        for upper in [false, true] {
            let angle: Float = upper ? opening : -0.07
            let axis = V3(cos(angle), 0, sin(angle))
            let normal = V3(-sin(angle), 0, cos(angle))
            let inward = upper ? -normal : normal
            let root = hinge + normal * (upper ? 2.4 : -2.4)
            for i in -5...5 {
                let t = Float(i) / 5
                let fan = t * 1.37
                let forward = (28 + 3 * cos(fan)) * cos(fan) * radial
                let sideways = 24 * sin(fan) * breadth
                let tip = root + axis * forward + V3(0, sideways, 0)
                let mid = root + (tip - root) * 0.55 - inward * 4.1
                add(root + V3(0, sideways * 0.12, 0), 3.2, mid, 4.6, .shell, k: 3, up: inward, t0: 0, t1: 0.55)
                add(mid, 4.6, tip, 3.7, .shell, k: 1.8, up: inward, t0: 0.55, t1: 1)
            }
        }
        // The pearl sits inside the lower shell and disappears inside the closed valves.
        let pearlR: Float = 7.3 * (1 - 0.30 * shut)
        let pearlC = hinge + V3(16 - 8 * shut, 0, 7 - 3 * shut + sin(time * 3) * 0.22 * (1 - shut))
        if shut < 0.90 { add(pearlC, pearlR, pearlC, pearlR, .pearl, k: 0) }
        let hc = proj(world(pearlC)), furC = NSColorCache.rgba(s.fur)
        out.u.headC = SIMD4(hc, pearlR); out.u.headF = SIMD4(viewDir(V3(1, 0, 0)), 0)
        out.u.headL = SIMD4(viewDir(V3(0, 1, 0)), 0); out.u.headU = SIMD4(viewDir(V3(0, 0, 1)), 0)
        out.u.fur = furC; out.u.fur2 = NSColorCache.rgba(s.fur2); out.u.eye = NSColorCache.rgba(s.eye); out.u.pupil = NSColorCache.rgba(s.pupil)
        out.u.outline = NSColorCache.rgba(s.outline); out.u.inner = NSColorCache.rgba(s.inner); out.u.acc = NSColorCache.rgba(s.accessoryColor)
        out.u.line = NSColorCache.rgba(s.inner)
        out.u.p1 = SIMD4(0, 2.5 * s.outlineWidth, eyes.rawValue, pose.eyeOpen)
        out.u.p2 = SIMD4(pose.mouth, spinner, 0, s.eyeSize); out.u.p3 = SIMD4(0.17 * shadow, s.pupilSize, Float(Animal.allCases.firstIndex(of: .clam)!), 0)
        out.u.view.z = Float(out.prims.count); out.u.view.w = time
        out.head = V2(hc.x, hc.y); out.paw = flat(hinge + V3(30, 0, 0)); out.earTop = flat(hinge + V3(10, 0, 32 * sin(opening)))
        return out
    }

    // Upright, original miniature figures. Their paws are driven by the same spring poses.
    if s.animal == .godzilla || s.animal == .vader {
        let dino = s.animal == .godzilla
        func ramp(_ x: Float) -> Float { let k = max(0, min(1, x)); return k * k * (3 - 2 * k) }
        let age = attackAge
        let charge: Float = age >= 0 ? (1 - ramp(age / 0.12)) : 0
        let blast: Float = age >= 0 ? (1 - ramp((age - 0.76) / 0.20)) : 0
        let jaw: Float = age >= 0 ? (0.75 + 0.25 * ramp(age / 0.045)) * (1 - ramp((age - 0.84) / 0.22)) : 0
        let swing: Float = age >= 0 ? ramp(age / 0.055) * (1 - ramp((age - 0.40) / 0.31)) : 0
        let sweep: Float = age >= 0 ? attackDirection * (1 - 2 * ramp((age - 0.055) / 0.32)) * swing : 0
        let recoil = dino ? blast * (1 + 0.22 * sin(time * 48)) : 0
        let crouch = (pose.hip.z - 33) * 0.65 - (dino ? charge * 4 : 0)
        let waist = V3(-5, 0, 31 + crouch)
        let shoulders = V3(2 - (dino ? charge * 5 : 0) - recoil * 3, 0, 55 + crouch + (dino ? charge * 3 : 0))
        let headLift: Float = dino ? charge * 7 + recoil * 2 : 0
        let headBack: Float = dino ? charge * 7 + recoil * 4 : 0
        let skull = V3(7 + (pose.head.x - 23) * 0.22 - headBack, pose.head.y * 0.35, 75 + (pose.head.z - 58) * 0.65 + headLift)
        let yaw = pose.headYaw * 0.7, pitch = pose.headPitch * 0.45 + (dino ? charge * 0.58 - blast * 0.13 : 0)
        let F = V3(cos(yaw) * cos(pitch), sin(yaw) * cos(pitch), sin(pitch))
        let L = V3(-sin(yaw), cos(yaw), 0), U = simd_cross(F, L), hs = s.head
        func H(_ f: Float, _ l: Float, _ u: Float) -> V3 { skull + (F * f + L * l + U * u) * hs }
        add(waist, (dino ? 17 : 12) * s.chub, shoulders, (dino ? 13 : 14) * s.chub, .figure, k: 5)
        add(shoulders, 10, skull - U * 8, 11, .figure, k: 4)
        var hand = shoulders
        for side in [Float(1), -1] {
            let hind = side > 0 ? pose.hl : pose.hr, fore = side > 0 ? pose.fl : pose.fr
            let foot = V3((hind.x + 20) * 0.65, side * 9, max(4, hind.z * 0.65))
            let knee = simd_mix(waist + V3(0, side * 8, 0), foot, V3(repeating: 0.48)) + V3(4, 0, 0)
            add(waist + V3(0, side * 8, 0), dino ? 9 : 7, knee, 7, .figure, k: 4)
            add(knee, 6.5, foot, 5.5, .figure, k: 3)
            add(foot, 6.5, foot + V3(dino ? 8 : 5, 0, 0), 5, .figure, k: 2)
            let shoulder = shoulders + V3(0, side * 12, -1)
            let attackX: Float = dino ? -charge * 6 + blast * 5 : (side < 0 ? 9 * swing : 0)
            let attackZ: Float = dino ? charge * 5 : (side < 0 ? 6 * swing : 0)
            var palm = shoulders + V3(8 + (fore.x - 13) * 0.48 + attackX, side * (15 + (dino ? jaw * 4 : 0)), -14 + (fore.z - 5) * 0.65 + attackZ)
            if !dino && side < 0 { palm += V3(5 * swing, (18 + 15 * sweep) * swing, 5 * swing) }
            let elbow = simd_mix(shoulder, palm, V3(repeating: 0.5)) - V3(4, 0, 1)
            add(shoulder, 6.5, elbow, 4.8, .figure, k: 3)
            add(elbow, 4.8, palm, 5, .figure, k: 3)
            if dino {
                for toe in -1...1 { add(palm + V3(2, Float(toe) * 2.8, 0), 1.2, palm + V3(5, Float(toe) * 2.8, -1), 0.6, .white, k: 0) }
            } else if side < 0 { hand = palm }
            out.bones.append([flat(shoulder), flat(elbow), flat(palm)])
            out.bones.append([flat(waist), flat(knee), flat(foot)])
        }
        var R: Float = 17 * hs
        if dino {
            add(waist + V3(10, 0, -4), 10, shoulders + V3(10, 0, -4), 8, .panel, k: 2)
            add(H(-3, 0, 1), 16 * hs, H(4, 0, -1), 13 * hs, .head, k: 4, up: U)
            // Articulated lower jaw: its own hinge, lower teeth, and dark throat.
            func J(_ f: Float, _ l: Float, _ u: Float) -> V3 {
                let a = jaw * 0.73, x = f - 3, z = u + 8
                return H(3 + x * cos(a) + z * sin(a), l, -8 - x * sin(a) + z * cos(a))
            }
            add(H(7, 0, -3), 7.5 * hs, H(22, 0, -4), 5.7 * hs, .muzzle, k: 2, up: U)
            add(H(3, 0, -8), 5.5 * hs, J(12, 0, -9), 4.2 * hs, .mouthInterior, k: 0)
            add(J(5, 0, -10), 5.2 * hs, J(22, 0, -10), 3.8 * hs, .figure, k: 1)
            for side in [Float(-1), 1] {
                for i in 0..<4 {
                    let x = Float(i) * 3.1 + 11
                    add(H(x, side * 4.6, -7.5), 1.15 * hs, H(x, side * 4.6, -10.7), 0.3 * hs, .white, k: 0)
                    add(J(x, side * 3.5, -8), 0.85 * hs, J(x, side * 3.5, -5.8), 0.25 * hs, .white, k: 0)
                }
            }
            for i in 0..<6 {
                let k = Float(i) / 5, center = simd_mix(waist, shoulders, V3(repeating: k)) - V3(13, 0, 0)
                add(center, 5, center + V3(-9 - 3 * sin(k * .pi), 0, 9), 0.8, .chargedFin, k: 0.4, t0: max(blast, charge * ramp(age * 5 - (1 - k) * 1.4)), t1: max(blast, charge * ramp(age * 5 - (1 - k) * 1.4)))
            }
            var last = waist - V3(8, 0, 4), tailPts = [flat(last)]
            for i in 0..<12 {
                let k = Float(i) / 12, next = last + V3(-4.8 * s.tail, sin(k * 4 + time * 2) * k * 2, -1.1 + 0.5 * sin(k * 3))
                add(last, 10 * (1 - k) + 1, next, 10 * (1 - Float(i + 1) / 12) + 1, .figure, k: 2)
                if i < 7 { add(last + V3(0, 0, 5), 3.4 * (1 - k), last + V3(-3, 0, 13 * (1 - k)), 0.5, .chargedFin, k: 0, t0: max(blast, charge * ramp(age * 5 - (1 - k))), t1: max(blast, charge * ramp(age * 5 - (1 - k)))) }
                last = next; tailPts.append(flat(last))
            }
            out.bones.append(tailPts)
            let emitter = H(25, 0, -9 - jaw * 4)
            let beamDir = simd_normalize(F - U * (0.18 + 0.12 * jaw))
            out.attackBase = flat(emitter); let dir = viewDir(beamDir); out.attackDir = V2(dir.x, dir.y)
            if blast > 0.01 {
                var reach = 95 * (0.85 + 0.15 * ramp(age / 0.045))
                let q = flat(emitter + beamDir) - flat(emitter), start = flat(emitter)
                if q.x > 0.001 { reach = min(reach, (canvasW - 13 - start.x) / q.x) }
                if q.x < -0.001 { reach = min(reach, (13 - start.x) / q.x) }
                if q.y > 0.001 { reach = min(reach, (canvasH - 13 - start.y) / q.y) }
                if q.y < -0.001 { reach = min(reach, (13 - start.y) / q.y) }
                reach = max(0, reach)
                let end = emitter + beamDir * reach
                let r = (2.8 + 1.0 * sin(time * 42)) * (0.35 + 0.65 * blast)
                add(emitter, r, end, r, .weapon, k: 0, t0: blast, t1: blast)
            }
        } else {
            // Helmet with a domed crown, flared rim, separate mask, eye lenses and grille.
            R = 18 * hs
            // Recessed mask behind a domed outer helmet, flared side skirts and V-brow.
            add(H(-4, 0, 7), 17.5 * hs, H(-3, 0, 0), 16.8 * hs, .helmet, k: 2)
            add(H(-8, 0, -5), 14 * hs, H(-9, 0, -14), 17 * hs, .helmet, k: 2)
            add(H(5, 0, 0), 11.6 * hs, H(7, 0, -11), 10.2 * hs, .mask, k: 1)
            for side in [Float(-1), 1] {
                // Skirt has a wide upper root and a thin flared lip, which projects beyond the mask.
                add(H(-1, side * 12, 3), 7.8 * hs, H(15.7, side * 18, -16), 3.5 * hs, .helmet, k: 4)
                add(H(-7, side * 11, -7), 8 * hs, H(9, side * 17, -16), 5.2 * hs, .helmet, k: 4)
                add(H(7, side * 12.5, 6), 4.7 * hs, H(15, side * 6.5, 8), 3.5 * hs, .helmet, k: 2)
                add(H(15, side * 6.5, 8), 3.5 * hs, H(16.2, 0, 4), 2.2 * hs, .helmet, k: 2)
            }
            // Cape hangs behind the torso and sways with the running gait.
            for side in [-1, 0, 1] {
                let y = Float(side)
                add(shoulders + V3(-8, y * 9, 0), 7, waist + V3(-14, y * 13, -17 + sin(time * 5 + y) * 2), 8, .panel, k: 3)
            }
            let chest = shoulders + V3(9.8, 0, -10)
            for j in -2...2 { add(chest + V3(0, Float(j) * 1.85, -3), 2, chest + V3(0, Float(j) * 1.85, 3), 2, .trim, k: 0) }
            for j in -1...1 { add(chest + V3(1.7, Float(j) * 2.5, 0), 0.85, chest + V3(1.7, Float(j) * 2.5, 2), 0.85, j == 0 ? .white : .energy, k: 0) }
            // Hilt and blade share a 3D direction, with depth-tested occlusion.
            let bladeDir = simd_normalize(V3(-0.28 + 0.95 * swing, -0.30 * (1 - swing) + 1.65 * sweep, 1 - 0.78 * swing))
            let hilt = hand + bladeDir * 3
            add(hand - bladeDir * 4, 2.1, hilt + bladeDir * 3, 2.1, .trim, k: 0)
            let emitter = hilt + bladeDir * 3
            add(emitter, 1.65, emitter + bladeDir * 44, 1.65, .weapon, k: 0, t0: 1, t1: 1)
            out.attackBase = flat(emitter); let dir = viewDir(bladeDir); out.attackDir = V2(dir.x, dir.y)
        }
        let hc = proj(world(skull)), furC = NSColorCache.rgba(s.fur), lum = simd_dot(V3(furC.x, furC.y, furC.z), V3(0.3, 0.59, 0.11))
        out.u.headC = SIMD4(hc, R); out.u.headF = SIMD4(viewDir(F), 0); out.u.headL = SIMD4(viewDir(L), 0); out.u.headU = SIMD4(viewDir(U), 0)
        out.u.fur = furC; out.u.fur2 = NSColorCache.rgba(s.fur2); out.u.eye = NSColorCache.rgba(s.eye); out.u.pupil = NSColorCache.rgba(s.pupil)
        out.u.outline = NSColorCache.rgba(s.outline); out.u.inner = NSColorCache.rgba(s.inner); out.u.acc = NSColorCache.rgba(s.accessoryColor)
        let rgb = V3(furC.x, furC.y, furC.z)
        out.u.line = SIMD4(lum < 0.25 ? rgb + (V3(repeating: 1) - rgb) * 0.26 : rgb * 0.72, 1)
        out.u.p1 = SIMD4(0, 2.5 * s.outlineWidth, dino && age >= 0 ? 0 : eyes.rawValue, pose.eyeOpen)
        out.u.p2 = SIMD4(dino ? 0 : pose.mouth, spinner, 0, s.eyeSize); out.u.p3 = SIMD4(0.17 * shadow, s.pupilSize, Float(Animal.allCases.firstIndex(of: s.animal)!), 0)
        out.u.view.z = Float(out.prims.count); out.u.view.w = time
        out.head = V2(hc.x, hc.y); out.earTop = flat(skull + V3(0, 0, 24)); out.paw = flat(hand)
        return out
    }

    // Torso
    let axis = simd_normalize(pose.chest - pose.hip)
    let dorsal = simd_normalize(V3(-axis.z, 0, axis.x) + V3(0, 0, 0.001))
    let hr = pose.hipR * s.chub, cr = pose.chestR * s.chub
    add(pose.hip, hr, pose.chest, cr, .body, k: 0, up: dorsal)

    // Hedgehog coat and tapered quills, anchored to the animated torso.
    if s.animal == .hedgehog {
        let side = V3(0, 1, 0)
        // Lift the front of the coat behind the head, beyond the ear tips.
        let rear = pose.hip - axis * 3 + dorsal * 4
        let front = pose.head - axis * 18 + dorsal * 6
        let rearR = hr * 1.1, frontR = cr * 1.02
        add(rear, rearR, front, frontR, .quillCoat, k: 3)
        for row in 0..<6 {
            let t = Float(row) / 5, center = simd_mix(rear, front, V3(repeating: t)), r = mix(rearR, frontR, t)
            for col in -2...2 {
                let angle = Float(col) * 0.62 + (row.isMultiple(of: 2) ? 0.10 : -0.10)
                let radial = dorsal * cos(angle) + side * sin(angle)
                let root = center + radial * (r * 0.91) - axis * (row == 0 ? 5 : 0)
                let tip = root + radial * (8 + Float((row + col + 2) % 3) * 1.2) - axis * 5
                add(root, 4.2, tip, 0.7, .quill, k: 0.6, up: radial)
            }
        }
        // A small rear fan gives the back edge the same spiky silhouette.
        for i in -2...2 {
            let angle = Float(i) * 0.48
            let radial = -axis * cos(angle) + dorsal * sin(angle)
            let root = rear + radial * (rearR * 0.91)
            add(root, 4.2, root + radial * 8, 0.7, .quill, k: 0.6, up: radial)
        }
    }

    // Head frame
    let cyaw = cos(pose.headYaw), syaw = sin(pose.headYaw), cp = cos(pose.headPitch), sp = sin(pose.headPitch), cr2 = cos(pose.headRoll), sr = sin(pose.headRoll)
    let F = V3(cyaw * cp, syaw * cp, sp), L0 = V3(-syaw, cyaw, 0), U0 = simd_cross(F, L0)
    let L = L0 * cr2 + U0 * sr, U = U0 * cr2 - L0 * sr
    let hs = s.head * 1.1
    func H(_ f: Float, _ l: Float, _ u: Float) -> V3 { pose.head + (F * f + L * l + U * u) * hs }
    let neckEnd = simd_mix(pose.chest, pose.head, V3(repeating: 0.6))
    add(pose.chest, cr * 0.92, neckEnd, 13 * hs, .neck, k: 9, up: dorsal)
    let R = 19 * hs
    add(H(-1.5, 0, 2), 18 * hs, H(3, 0, -3), 16 * hs, .head, k: 8, up: U)
    if s.animal == .fox || s.animal == .dog { add(H(8, 0, -6), 10 * hs, H(s.animal == .fox ? 23 : 19, 0, -7), (s.animal == .fox ? 3.2 : 7) * hs, .muzzle, k: 5, up: U) }
    if s.animal == .bear { add(H(8, 0, -6), 9 * hs, H(15, 0, -6), 7 * hs, .muzzle, k: 3, up: U) }

    if s.animal == .hedgehog { add(H(8, 0, -5), 9 * hs, H(23, 0, -6), 3.1 * hs, .muzzle, k: 4, up: U) }

    // Ears
    let e = s.ears, back = pose.earBack
    for side in [Float(1), -1] {
        switch s.animal {
        case .bunny:
            let flop = 0.12 + back * 0.7
            let mid = H(-3 - 18 * flop, side * 9, 12 + 22 * e), tip = H(-4 - 46 * flop, side * (11 + 6 * flop), 10 + 46 * e * (1 - flop * 0.5))
            add(H(-1, side * 7, 11), 6, mid, 7.2, .ear, k: 5, up: F, t0: 0, t1: 0.5, side: side)
            add(mid, 7.2, tip, 3.6, .ear, k: 3, up: F, t0: 0.5, t1: 1, side: side)
        case .hedgehog:
            add(H(-3, side * 12, 9), 5 * e, H(-5 - 3 * back, side * 14, 15), 4.5 * e, .ear, k: 2, up: F, side: side)
        case .bear:
            add(H(-2, side * 12, 12), 7 * e, H(-3 - 4 * back, side * 14, 17), 7 * e, .ear, k: 2, up: F, side: side)
        case .dog:
            add(H(-2, side * 13, 12), 6, H(-3 - 6 * back, side * 20, 6), 7.5 * e, .ear, k: 3, up: F, t1: 0.5, side: side)
            add(H(-3 - 6 * back, side * 20, 6), 7.5 * e, H(-2 - 12 * back, side * 21, 6 - 15 * e), 6 * e, .ear, k: 2, up: F, t0: 0.5, side: side)
        default:
            // Two bones, wide in the middle, for a leaf shape instead of a spike.
            let tall = (24 - 6 * back) * e * (1 - pose.tuck * 0.55)
            let mid = H(-2.5 - 4 * back, side * (11 + 2 * back), 9 + tall * 0.5), tip = H(-4 - 11 * back, side * (13 + 6 * back), 9 + tall)
            add(H(-2, side * 9, 7), 10.5, mid, 6.9, .ear, k: 6, up: F, t0: 0, t1: 0.5, side: side)
            add(mid, 6.9, tip, 1.5 + pose.tuck * 3, .ear, k: 5, up: F, t0: 0.5, t1: 1, side: side)
        }
    }

    // Legs: shoulder -> knee -> paw
    func leg(_ root: V3, _ paw: V3, front: Bool) {
        let bend: Float = front ? -2 : 4
        let knee = simd_mix(root, paw, V3(repeating: 0.52)) + V3(bend, 0, 0)
        let foot = paw + V3(3.2, 0, 0)
        add(root, front ? 8 : 9.4, knee, 6.7, front ? .foreleg : .hindleg, k: 6, t1: 0.5)
        add(knee, 6.7, paw, 6, front ? .forelow : .hindlow, k: 4, t0: 0.5)
        add(paw, 6.2, foot, 6, .paw, k: 2)
        out.bones.append([flat(root), flat(knee), flat(paw), flat(foot)])
    }
    leg(pose.chest + V3(0, 6, -3), pose.fl, front: true); leg(pose.chest + V3(0, -6, -3), pose.fr, front: true)
    leg(pose.hip + V3(-1, 7, -3), pose.hl, front: false); leg(pose.hip + V3(-1, -7, -3), pose.hr, front: false)

    // Tail
    var tp = pose.hip + pose.tailBase, el = pose.tailUp, sd = pose.tailSide
    var tailBones = [flat(pose.hip), flat(tp)]
    let short = s.animal == .bunny || s.animal == .bear || s.animal == .hedgehog
    if short {
        let n = pose.hip + V3(-hr * 0.95, 0, 4)
        let r: Float = s.animal == .hedgehog ? 4 * s.tail : 7 * s.tail
        add(n, r, n + V3(-1, 0, 1), r, s.animal == .bunny ? .white : .tail, k: 1)
    } else {
        let n = 18, seg = 60 * s.tail * (1 - pose.tuck * 0.55) / Float(n)
        for i in 0..<n {
            let dir = V3(-cos(el) * cos(sd), cos(el) * sin(sd), sin(el))
            var q = tp + dir * seg
            if !rolling { q.z = max(q.z, 4.5) }
            let t0 = Float(i) / Float(n), t1 = Float(i + 1) / Float(n)
            func rad(_ t: Float) -> Float {
                let thin = 5.2 - 2.2 * t
                return thin + (s.fluff - 1) * 4.2 * sin(.pi * min(1, 0.12 + t * 0.86)) + (t == 0 ? 0.8 : 0)
            }
            add(tp, rad(t0), q, rad(t1), .tail, k: i == 0 ? 7 : 1.5, up: V3(-1, 0, 0), t0: t0, t1: t1)
            tp = q; tailBones.append(flat(q))
            // Curls more towards the tip, with a slow wave running down it.
            let u = Float(i) / Float(n - 1), share = 7 / Float(n) * (0.55 + 0.9 * u)
            el += pose.tailCurl * 1.16 * share; sd += (pose.tailSideCurl + pose.tailWave * sin(time * 3.2 - u * 3.4)) * share
        }
    }

    // Accessories
    switch s.accessory {
    case .none: break
    case .collar, .bow:
        let n = simd_mix(pose.chest, pose.head, V3(repeating: 0.42)), f = simd_normalize(pose.head - pose.chest)
        let fw = simd_normalize(V3(f.z, 0, -f.x) + V3(0.001, 0, 0)), r = 12.6 * max(s.chub, hs)
        var prev = n + fw * r * 0.9
        for i in 1...10 {
            let a = Float(i) / 10 * 2 * .pi, q = n + (fw * cos(a) * 0.9 + V3(0, 1, 0) * sin(a)) * r
            add(prev, 2.6, q, 2.6, .acc, k: 0); prev = q
        }
        let c = n + fw * (r + 2.5) - f * 1
        if s.accessory == .collar { add(c - f * 2.5, 4, c - f * 3, 4, .white, k: 0) }
        else {
            for y in [Float(1), -1] { add(c + V3(0, y * 1, 0), 1.6, c + V3(0, y * 8.5, 0) + f * 0.5, 5, .acc, k: 0) }
            add(c + fw * 2, 2.6, c + fw * 2, 2.5, .white, k: 0)
        }
    case .cape:
        // Three soft strands from the shoulders, close enough to read as one cloth.
        let back = simd_normalize(pose.hip - pose.chest), n = simd_mix(pose.chest, pose.head, V3(repeating: 0.3))
        for y in [Float(0), -1, 1] {
            let flap = sin(time * (4 + 13 * wind) + y * 1.3) * (0.6 + 4.4 * wind)
            let a = n + V3(-3, y * 7, 3), b = simd_mix(pose.chest, pose.hip, V3(repeating: 0.55)) + dorsal * (hr + 1.5 + 5 * wind) + V3(0, y * 9, flap * 0.4)
            var c = pose.hip + dorsal * (hr + 0.5 + 9 * wind) + back * (6 + 10 * wind) + V3(0, y * 12, flap)
            var d = c + simd_mix(V3(-5, y * 2, -14), V3(-19, y * 3, 3) + V3(0, 0, -flap * 1.7), V3(repeating: wind))
            if !rolling { c.z = max(c.z, 7); d.z = max(d.z, 5) }
            add(a, 5, b, 5.5, .acc, k: 3); add(b, 5.5, c, 6, .acc, k: 3); add(c, 6, d, 5, .acc, k: 3)
        }
        let f = simd_normalize(pose.head - pose.chest), fw = simd_normalize(V3(f.z, 0, -f.x) + V3(0.001, 0, 0)), r = 12.4 * max(s.chub, hs), o = simd_mix(pose.chest, pose.head, V3(repeating: 0.4))
        var prev = o + fw * r * 0.9
        for i in 1...10 { let g = Float(i) / 10 * 2 * .pi, q = o + (fw * cos(g) * 0.9 + V3(0, 1, 0) * sin(g)) * r; add(prev, 2.8, q, 2.8, .acc, k: 0); prev = q }
    case .santa:
        let tilt = sin(time * 2) * 2
        var prev = H(1, 12.5, 14.5)
        for i in 1...10 { let a = Float(i) / 10 * 2 * .pi, q = H(1 + 10 * -sin(a), 12.5 * cos(a), 14.5); add(prev, 3.6, q, 3.6, .white, k: 0); prev = q }
        add(H(0, 0, 17), 11.5, H(-5, 4, 33), 5.5, .acc, k: 0)
        add(H(-5, 4, 33), 5.5, H(-12, 14 + tilt, 34), 2.6, .acc, k: 1)
        add(H(-13, 18 + tilt, 30), 4.8, H(-13, 18 + tilt, 30.1), 4.8, .white, k: 0)
    }

    // Face frame, colours and switches for the shader
    let hc = proj(world(H(1.2, 0, 0)))
    let furC = NSColorCache.rgba(s.fur), lum = simd_dot(V3(furC.x, furC.y, furC.z), V3(0.3, 0.59, 0.11))
    out.u.headC = SIMD4(hc, R)
    out.u.headF = SIMD4(viewDir(F), 0); out.u.headL = SIMD4(viewDir(L), 0); out.u.headU = SIMD4(viewDir(U), 0)
    out.u.fur = furC; out.u.fur2 = NSColorCache.rgba(s.fur2); out.u.eye = NSColorCache.rgba(s.eye); out.u.pupil = NSColorCache.rgba(s.pupil)
    out.u.outline = NSColorCache.rgba(s.outline); out.u.inner = NSColorCache.rgba(s.inner); out.u.acc = NSColorCache.rgba(s.accessoryColor)
    let l3 = V3(furC.x, furC.y, furC.z)
    out.u.line = SIMD4(lum < 0.25 ? l3 + (V3(repeating: 1) - l3) * 0.26 : l3 * 0.72, 1)
    out.u.p1 = SIMD4(Float(s.pattern.rawValue), 3.4 * s.outlineWidth, eyes.rawValue, pose.eyeOpen)
    out.u.p2 = SIMD4(pose.mouth, spinner, s.nose ? 1 : 0, s.eyeSize)
    out.u.p3 = SIMD4(0.17 * shadow, s.pupilSize, Float(Animal.allCases.firstIndex(of: s.animal)!), 0)
    out.u.view.z = Float(out.prims.count); out.u.view.w = time
    out.head = V2(hc.x, hc.y)
    let e1 = flat(H(-4, 13, 38)), e2 = flat(H(-4, -13, 38))
    out.earTop = V2(hc.x, max(e1.y, e2.y))
    let lead = clamp01((pose.fr.x - pose.fl.x) / 12 + 0.5)
    out.paw = flat(simd_mix(pose.fl, pose.fr, V3(repeating: lead)) + V3(5, 0, -4))
    out.bones.append(tailBones)
    out.bones.append([flat(pose.hip), flat(simd_mix(pose.hip, pose.chest, V3(repeating: 0.5))), flat(pose.chest), flat(neckEnd), flat(pose.head)])
    out.bones.append([flat(pose.head), flat(H(-2, 9, 14)), flat(H(-4, 13, 36))]); out.bones.append([flat(pose.head), flat(H(-2, -9, 14)), flat(H(-4, -13, 36))])
    return out
}

import AppKit
enum NSColorCache {
    private static var map: [String: SIMD4<Float>] = [:]
    static func rgba(_ h: String) -> SIMD4<Float> {
        if let c = map[h] { return c }
        if map.count > 400 { map.removeAll() }
        let c = NSColor(hex: h).rgba; map[h] = c; return c
    }
}

